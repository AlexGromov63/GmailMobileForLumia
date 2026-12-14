using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using GmailMobile.Models;

namespace GmailMobile.Services
{
    internal sealed class MessageTooLargeException : Exception
    {
    }

    internal sealed class MailboxPage
    {
        internal Email[] Emails = new Email[0];
        internal string NextCursor;
        internal bool HasMore;
    }

    internal sealed class GmailImap : IDisposable
    {
        private readonly MailConnection wire;

        internal GmailImap(CancellationToken cancellation = default(CancellationToken))
        {
            wire = new MailConnection(cancellation);
        }
        private readonly Dictionary<string, string> folders = new Dictionary<string, string>
        {
            ["INBOX"] = "\"INBOX\""
        };
        private const int ListPreviewBytes = 8192;
        private const long MaxMessageBytes = 64L * 1024 * 1024;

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
        private async Task CommandAsync(string command, Action<string, byte[]> receive = null, int maxLine = 65536)
        {
            string tag = "A" + (++sequence).ToString(CultureInfo.InvariantCulture);
            await wire.WriteAsync(tag + " " + command);
            while (true)
            {
                string line = await wire.LineAsync(maxLine);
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

        private async Task OpenAsync(MailAccount account, string folder, bool moving, bool writable = false)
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
                    if (!list.Success) return;
                    string mailbox = list.Groups[2].Value;
                    if (bytes != null)
                    {
                        // Mailbox names may be returned as literals, including
                        // modified UTF-7 names. Preserve their octets in quotes.
                        var name = new char[bytes.Length];
                        for (int i = 0; i < bytes.Length; i++) name[i] = (char)bytes[i];
                        string literalName = new string(name);
                        if (literalName.IndexOfAny(new[] { '\r', '\n', '\0' }) >= 0)
                            throw new IOException("Invalid Gmail folder name.");
                        mailbox = "\"" + literalName.Replace("\\", "\\\\").Replace("\"", "\\\"") + "\"";
                    }
                    foreach (string attr in list.Groups[1].Value.Split(' '))
                    {
                        string key = attr.TrimStart('\\').ToUpperInvariant();
                        if (key == "TRASH" || key == "SENT" || key == "DRAFTS")
                            folders[key] = mailbox;
                    }
                });
            }
            if (!folders.ContainsKey(folder) || (moving && !folders.ContainsKey("TRASH")))
                throw new IOException("Gmail did not list this folder. Check Show in IMAP in Gmail settings.");
            await CommandAsync(((moving || writable) ? "SELECT " : "EXAMINE ") + folders[folder], (line, data) =>
            {
                var exists = Regex.Match(line, @"^\* (\d+) EXISTS");
                if (exists.Success) count = int.Parse(exists.Groups[1].Value, CultureInfo.InvariantCulture);
                var uid = Regex.Match(line, @"\[UIDVALIDITY (\d+)\]");
                if (uid.Success) validity = uid.Groups[1].Value;
            });
            if (validity == null) throw new IOException("Gmail did not identify the mailbox.");
        }

        internal async Task<Email[]> FetchAsync(MailAccount account, string folder, int limit, string category = null)
        {
            await OpenAsync(account, folder, false);
            if (count == 0) return new Email[0];

            if (!string.IsNullOrEmpty(category))
            {
                // Gmail answers with every matching UID in ascending order on a
                // single line. Keep only the newest ones while parsing, so a
                // large inbox does not allocate a huge array on the phone.
                var newest = new Queue<long>();
                var wanted = Math.Max(1, Math.Min(25, limit));
                await CommandAsync("UID SEARCH X-GM-RAW \"" + CategoryQuery(category) + "\"", (line, data) =>
                {
                    if (data != null || !line.StartsWith("* SEARCH", StringComparison.OrdinalIgnoreCase)) return;
                    long uid = 0;
                    bool digits = false;
                    for (int i = 7; i < line.Length; i++)
                    {
                        char current = line[i];
                        if (current >= '0' && current <= '9')
                        {
                            uid = uid * 10 + (current - '0');
                            digits = true;
                        }
                        else if (digits)
                        {
                            newest.Enqueue(uid);
                            if (newest.Count > wanted) newest.Dequeue();
                            uid = 0;
                            digits = false;
                        }
                    }
                    if (digits)
                    {
                        newest.Enqueue(uid);
                        if (newest.Count > wanted) newest.Dequeue();
                    }
                }, 1048576);
                if (newest.Count == 0) return new Email[0];

                return await FetchMessagesAsync(folder,
                    "UID FETCH " + string.Join(",", newest),
                    ListPreviewBytes);
            }

            string range = "FETCH " + Math.Max(1, count - limit + 1).ToString(CultureInfo.InvariantCulture) + ":*";
            return await FetchMessagesAsync(folder, range, ListPreviewBytes);
        }

        // Cursor is a folder/UIDVALIDITY/UID identity, so arrivals and deletions
        // cannot shift the next page as sequence-number offsets would.
        internal async Task<MailboxPage> FetchPageAsync(MailAccount account, string folder,
            string category, string beforeId, int pageSize = 25)
        {
            await OpenAsync(account, folder, false);
            var result = new MailboxPage();
            long before = long.MaxValue;
            if (!string.IsNullOrEmpty(beforeId))
            {
                if (!beforeId.StartsWith(folder + ":", StringComparison.Ordinal))
                    throw new IOException("The mailbox changed. Refresh the mailbox.");
                before = long.Parse(CheckId(beforeId), CultureInfo.InvariantCulture);
            }
            if (count == 0 || before <= 1) return result;
            int wanted = Math.Max(1, Math.Min(25, pageSize));
            var newest = new SortedSet<long>();
            string criteria = before == long.MaxValue ? "ALL" :
                "UID 1:" + (before - 1).ToString(CultureInfo.InvariantCulture);
            if (!string.IsNullOrEmpty(category)) criteria += " X-GM-RAW \"" + CategoryQuery(category) + "\"";
            await CommandAsync("UID SEARCH " + criteria, (line, data) =>
            {
                if (data != null || !line.StartsWith("* SEARCH", StringComparison.OrdinalIgnoreCase)) return;
                long uid = 0;
                bool digits = false;
                // Keep only one page plus a lookahead UID, including if a server
                // returns UIDs out of order. No Split/array of the whole mailbox.
                for (int i = 8; i <= line.Length; i++)
                {
                    char c = i < line.Length ? line[i] : ' ';
                    if (c >= '0' && c <= '9')
                    {
                        if (uid > (uint.MaxValue - (c - '0')) / 10L)
                            throw new IOException("Invalid Gmail message ID.");
                        uid = uid * 10 + (c - '0'); digits = true;
                    }
                    else if (digits)
                    {
                        if (uid > 0 && uid < before) newest.Add(uid);
                        if (newest.Count > wanted + 1) newest.Remove(newest.Min);
                        uid = 0; digits = false;
                    }
                }
            }, 1048576);
            result.HasMore = newest.Count > wanted;
            if (result.HasMore) newest.Remove(newest.Min);
            if (newest.Count == 0) return result;
            result.NextCursor = folder + ":" + validity + ":" + newest.Min.ToString(CultureInfo.InvariantCulture);
            result.Emails = await FetchMessagesAsync(folder, "UID FETCH " + string.Join(",", newest), ListPreviewBytes);
            // The cursor advances over requested UIDs even if they were deleted
            // between SEARCH and FETCH. Full bodies remain in the disk-backed reader.
            foreach (var email in result.Emails) email.Body = email.Snippet;
            return result;
        }

        private async Task<Email[]> FetchMessagesAsync(string folder, string command, int maxBytes)
        {
            var messages = new List<Email>();
            await CommandAsync(command + " (UID FLAGS RFC822.SIZE BODY.PEEK[]<0." +
                maxBytes.ToString(CultureInfo.InvariantCulture) + ">)", (line, data) =>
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

        internal async Task DownloadAsync(MailAccount account, string id, CancellationToken cancellation,
            Func<byte[], long, Task> receive)
        {
            await OpenAsync(account, id.Split(':')[0], false);
            string uid = CheckId(id);
            long offset = 0, messageSize = -1;
            while (true)
            {
                cancellation.ThrowIfCancellationRequested();
                byte[] chunk = null;
                long responseOffset = -1;
                await CommandAsync("UID FETCH " + uid + " (UID RFC822.SIZE BODY.PEEK[]<" +
                    offset.ToString(CultureInfo.InvariantCulture) + "." + (offset == 0 ? "65536" : "262144") + ">)", (line, data) =>
                {
                    if (data == null || !Regex.IsMatch(line, @"\bUID " + uid + @"\b")) return;
                    var origin = Regex.Match(line, @"BODY\[\]<(\d+)>", RegexOptions.IgnoreCase);
                    var size = Regex.Match(line, @"RFC822\.SIZE (\d+)", RegexOptions.IgnoreCase);
                    if (origin.Success) responseOffset = long.Parse(origin.Groups[1].Value, CultureInfo.InvariantCulture);
                    if (size.Success)
                    {
                        long currentSize = long.Parse(size.Groups[1].Value, CultureInfo.InvariantCulture);
                        if (currentSize > MaxMessageBytes) throw new MessageTooLargeException();
                        if (messageSize >= 0 && currentSize != messageSize) throw new IOException("Message changed during download.");
                        messageSize = currentSize;
                    }
                    chunk = data;
                });
                if (chunk == null || responseOffset != offset || messageSize < 0)
                    throw new IOException("Message download was interrupted. Retry to load it again.");
                // A zero-byte message is valid and has no following chunk.
                if (chunk.Length == 0)
                {
                    if (offset == messageSize) break;
                    throw new IOException("Message download was interrupted. Retry to load it again.");
                }
                if (offset + chunk.Length > messageSize) throw new IOException("Unexpected message length.");
                await receive(chunk, messageSize);
                offset += chunk.Length;
                if (offset == messageSize) break;
            }
        }

        internal async Task MarkReadAsync(MailAccount account, string id)
        {
            await OpenAsync(account, id.Split(':')[0], false, true);
            string uid = CheckId(id);
            bool exists = false;
            await CommandAsync("UID FETCH " + uid + " (UID)", (line, bytes) =>
            {
                if (Regex.IsMatch(line, @"\bUID " + uid + @"\b")) exists = true;
            });
            if (!exists) throw new IOException("Message moved or removed. Refresh the mailbox.");
            await CommandAsync("UID STORE " + uid + @" +FLAGS.SILENT (\Seen)");
        }

        private static string CategoryQuery(string category)
        {
            switch (category)
            {
                case "social": return "in:inbox category:social";
                case "promotions": return "in:inbox category:promotions";
                case "updates": return "in:inbox category:updates";
                case "forums": return "in:inbox category:forums";
                default: return "in:inbox category:primary";
            }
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
