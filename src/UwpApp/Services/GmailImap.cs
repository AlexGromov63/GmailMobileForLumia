using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using GmailMobile.Models;

namespace GmailMobile.Services
{
    internal sealed class GmailImap : IDisposable
    {
        private readonly MailConnection wire = new MailConnection();
        private readonly Dictionary<string, string> folders = new Dictionary<string, string>
        {
            ["INBOX"] = "\"INBOX\""
        };
        private int sequence;
        private string validity;
        private bool canMove;
        private int count;

        internal static async Task VerifyAsync(MailAccount account)
        {
            using (var client = new GmailImap())
                await client.OpenAsync(account, "INBOX", false);
        }

        // Consume the entire tagged response, including any unsolicited updates.
        private async Task CommandAsync(string command, Action<string, byte[]> receive = null)
        {
            string tag = "A" + (++sequence).ToString(CultureInfo.InvariantCulture);
            await wire.WriteAsync(tag + " " + command);
            while (true)
            {
                string line = await wire.LineAsync();
                if (line.StartsWith(tag + " ", StringComparison.Ordinal))
                {
                    if (line.StartsWith(tag + " OK", StringComparison.OrdinalIgnoreCase)) return;
                    if (command.StartsWith("LOGIN ", StringComparison.Ordinal) &&
                        line.IndexOf(" NO ", StringComparison.OrdinalIgnoreCase) >= 0)
                        throw new MailLoginException();
                    throw new IOException("Gmail refused " + command.Split(' ')[0] + ". Check the mailbox and try again.");
                }
                if (!line.StartsWith("* ") || line.StartsWith("* BYE"))
                    throw new IOException("Gmail ended the IMAP session.");
                byte[] literal = null;
                var size = Regex.Match(line, @"\{(\d+)\}$");
                if (size.Success)
                {
                    literal = await wire.ReadAsync(int.Parse(size.Groups[1].Value, CultureInfo.InvariantCulture));
                    line += await wire.LineAsync();
                }
                receive?.Invoke(line, literal);
            }
        }

        private async Task OpenAsync(MailAccount account, string folder, bool moving)
        {
            await wire.ConnectAsync(false);
            if (!(await wire.LineAsync()).StartsWith("* OK")) throw new IOException("Gmail IMAP unavailable.");
            if (!MailConnection.IsAddress(account.Address) || !Regex.IsMatch(account.Password, @"\A[a-zA-Z0-9]{16}\z"))
                throw new MailLoginException();
            await CommandAsync("LOGIN \"" + account.Address + "\" \"" + account.Password + "\"");
            if (moving || folder != "INBOX")
            {
                if (moving)
                    await CommandAsync("CAPABILITY", (line, data) =>
                    {
                        if (Regex.IsMatch(line, @"\bMOVE\b", RegexOptions.IgnoreCase)) canMove = true;
                    });
                await CommandAsync("LIST \"\" \"*\"", (line, bytes) =>
                {
                    var list = Regex.Match(line, "^\\* LIST \\(([^)]*)\\) \"[^\\\"]*\" (.+)$", RegexOptions.IgnoreCase);
                    if (!list.Success || bytes != null) return;
                    foreach (string attr in list.Groups[1].Value.Split(' '))
                    {
                        string key = attr.TrimStart('\\').ToUpperInvariant();
                        if (key == "TRASH" || key == "SENT" || key == "DRAFTS")
                            folders[key] = list.Groups[2].Value;
                    }
                });
            }
            if (!folders.ContainsKey(folder) || (moving && !folders.ContainsKey("TRASH")))
                throw new IOException("Gmail did not list this folder. Check Show in IMAP in Gmail settings.");
            await CommandAsync((moving ? "SELECT " : "EXAMINE ") + folders[folder], (line, data) =>
            {
                var exists = Regex.Match(line, @"^\* (\d+) EXISTS");
                if (exists.Success) count = int.Parse(exists.Groups[1].Value, CultureInfo.InvariantCulture);
                var uid = Regex.Match(line, @"\[UIDVALIDITY (\d+)\]");
                if (uid.Success) validity = uid.Groups[1].Value;
            });
            if (validity == null) throw new IOException("Gmail did not identify the mailbox.");
        }

        internal async Task<Email[]> FetchAsync(MailAccount account, string folder, int limit, string id = null)
        {
            await OpenAsync(account, folder, false);
            if (count == 0) return new Email[0];
            string range = "FETCH " + Math.Max(1, count - limit + 1).ToString(CultureInfo.InvariantCulture) + ":*";
            if (id != null) range = "UID FETCH " + CheckId(id);
            int max = id == null ? 32768 : 4194304;
            var messages = new List<Email>();
            await CommandAsync(range + " (UID FLAGS RFC822.SIZE BODY.PEEK[]<0." +
                max.ToString(CultureInfo.InvariantCulture) + ">)", (line, data) =>
            {
                if (data == null) return;
                var uid = Regex.Match(line, @"\bUID (\d+)");
                if (!uid.Success) throw new IOException("Missing Gmail message ID.");
                var size = Regex.Match(line, @"RFC822\.SIZE (\d+)");
                var email = MailMime.Parse(data);
                email.Id = folder + ":" + validity + ":" + uid.Groups[1].Value;
                email.IsRead = line.IndexOf(@"\Seen", StringComparison.OrdinalIgnoreCase) >= 0;
                email.IsInTrash = folder == "TRASH";
                email.IsPartial = size.Success && long.Parse(size.Groups[1].Value, CultureInfo.InvariantCulture) > data.Length;
                messages.Add(email);
            });
            messages.Sort((a, b) => Uid(b.Id).CompareTo(Uid(a.Id)));
            return messages.ToArray();
        }

        private static long Uid(string id) => long.Parse(id.Split(':')[2], CultureInfo.InvariantCulture);

        private string CheckId(string id)
        {
            var parts = id.Split(':');
            if (parts.Length != 3 || parts[1] != validity || !Regex.IsMatch(parts[2], @"\A[0-9]+\z"))
                throw new IOException("The mailbox changed. Refresh and reopen the message.");
            return parts[2];
        }

        internal async Task TrashAsync(MailAccount account, string id)
        {
            string folder = id.Split(':')[0];
            if (folder == "TRASH") throw new InvalidOperationException("Already in Trash.");
            await OpenAsync(account, folder, true);
            string uid = CheckId(id);
            if (canMove)
                await CommandAsync("UID MOVE " + uid + " " + folders["TRASH"]);
            else
                await CommandAsync("UID STORE " + uid + " +X-GM-LABELS (" + folders["TRASH"] + ")");
        }

        public void Dispose() => wire.Dispose();
    }
}
