using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using System.Text;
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
        // EXAMINE returns this even when the folder/category has no messages.
        internal string UidValidity;
    }

    /// <summary>
    /// One bounded INBOX synchronization snapshot: the STATUS values plus, on
    /// an incremental run only, up to 25 newest new-message previews. Emails
    /// keep Gmail's ascending UID order and the usual folder:UIDVALIDITY:UID
    /// identity.
    /// </summary>
    internal sealed class InboxSyncSnapshot
    {
        internal string UidValidity;
        internal long UidNext;
        internal int UnreadCount;
        internal Email[] NewMessages = new Email[0];
        // Total new UIDs seen after the high-water mark. It can exceed
        // NewMessages.Length because only the newest 25 previews are fetched.
        internal int NewMessageCount;
        internal long FirstMatchedUid;
        internal long HighestFetchedUid;
        // True for a first run, UIDVALIDITY change, or an invalid persisted
        // high-water cursor at/above UIDNEXT. Consumers must reset with us.
        internal bool IsBaseline;
    }

    internal sealed class MailboxUidValidityChangedException : IOException
    {
        internal MailboxUidValidityChangedException(string folder, string uidValidity)
            : base("The mailbox changed. Refresh the mailbox.")
        {
            Folder = folder;
            UidValidity = uidValidity;
        }
        internal string Folder { get; }
        internal string UidValidity { get; }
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
                        IsCredentialRejection(line, tag))
                        throw new MailLoginException();
                    throw new IOException("Gmail refused " + command.Split(' ')[0] + ". Check the mailbox and try again.");
                }
                if (!line.StartsWith("* ") || line.StartsWith("* BYE"))
                    throw new IOException("Gmail ended the IMAP session.");
                byte[] literal = null;
                var size = Regex.Match(line, @"\{(\d+)\}$");
                if (size.Success)
                {
                    if (!int.TryParse(size.Groups[1].Value, NumberStyles.None, CultureInfo.InvariantCulture, out int literalSize) ||
                        literalSize < 0 || literalSize > MaxMessageBytes)
                        throw new IOException("Gmail response literal too large.");
                    literal = await wire.ReadAsync(literalSize);
                    line += await wire.LineAsync();
                }
                receive?.Invoke(line, literal);
            }
        }

        // Parses SEARCH as bounded chunks instead of retaining the complete
        // server line. UID state crosses chunk boundaries; all other response
        // lines retain the ordinary 64 KiB protocol limit.
        private sealed class SearchResponse
        {
            private readonly StringBuilder line = new StringBuilder();
            private readonly Action<long> found;
            private bool decided, search, digits;
            private long uid;

            internal SearchResponse(Action<long> found) { this.found = found; }

            internal void Write(string chunk)
            {
                if (!decided)
                {
                    line.Append(chunk);
                    if (line.Length < 8) return;
                    decided = true;
                    search = line.ToString(0, 8).Equals("* SEARCH", StringComparison.OrdinalIgnoreCase);
                    if (search)
                    {
                        string initial = line.ToString();
                        line.Clear();
                        Parse(initial, 8);
                    }
                    return;
                }
                if (search) { Parse(chunk, 0); return; }
                if (line.Length + chunk.Length > 65536)
                    throw new IOException("Gmail response line too long.");
                line.Append(chunk);
            }

            private void Parse(string chunk, int start)
            {
                for (int i = start; i < chunk.Length; i++)
                {
                    char c = chunk[i];
                    if (c >= '0' && c <= '9')
                    {
                        if (uid > (uint.MaxValue - (c - '0')) / 10L)
                            throw new IOException("Invalid Gmail message ID.");
                        uid = uid * 10 + (c - '0');
                        digits = true;
                    }
                    else if (digits) Emit();
                }
            }

            private void Emit()
            {
                if (uid > 0) found(uid);
                uid = 0;
                digits = false;
            }

            internal bool Finish(out string text)
            {
                if (!decided) { decided = true; search = false; }
                if (search)
                {
                    if (digits) Emit();
                    text = null;
                    return true;
                }
                text = line.ToString().TrimEnd('\r');
                return false;
            }
        }

        private async Task SearchCommandAsync(string command, Action<long> found)
        {
            string tag = "A" + (++sequence).ToString(CultureInfo.InvariantCulture);
            await wire.WriteAsync(tag + " " + command);
            while (true)
            {
                var response = new SearchResponse(found);
                await wire.StreamLineAsync(response.Write);
                if (response.Finish(out string line)) continue;
                if (line.StartsWith(tag + " ", StringComparison.Ordinal))
                {
                    if (line.StartsWith(tag + " OK", StringComparison.OrdinalIgnoreCase)) return;
                    throw new IOException("Gmail refused SEARCH. Check the mailbox and try again.");
                }
                if (!line.StartsWith("* ") || line.StartsWith("* BYE", StringComparison.OrdinalIgnoreCase))
                    throw new IOException("Gmail ended the IMAP session.");
            }
        }

        // Login only. STATUS and other mailbox metadata commands run in the
        // authenticated (not yet selected) state; SELECT/EXAMINE callers use
        // this before opening a folder.
        // A tagged NO can also mean throttling, a temporary outage or too
        // many concurrent sessions. Only an explicit auth failure invalidates
        // stored credentials on an unattended connection.
        internal static bool IsCredentialRejection(string response, string tag) =>
            response.StartsWith(tag + " NO [AUTHENTICATIONFAILED]", StringComparison.OrdinalIgnoreCase);

        internal static void ValidateCredentials(MailAccount account)
        {
            if (account == null || !MailConnection.IsAddress(account.Address) ||
                !Regex.IsMatch(account.Password, @"\A[a-zA-Z0-9]{16}\z"))
                throw new MailLoginException();
        }

        private async Task ConnectAsync(MailAccount account)
        {
            await wire.ConnectAsync(false);
            if (!(await wire.LineAsync()).StartsWith("* OK")) throw new IOException("Gmail IMAP unavailable.");
            ValidateCredentials(account);
            await CommandAsync("LOGIN \"" + account.Address + "\" \"" + account.Password + "\"");
        }

        private async Task OpenAsync(MailAccount account, string folder, bool moving, bool writable = false, string destination = "TRASH")
        {
            await ConnectAsync(account);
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
                        if (key == "TRASH" || key == "SENT" || key == "DRAFTS" || key == "JUNK" || key == "SPAM")
                            folders[key == "JUNK" ? "SPAM" : key] = mailbox;
                    }
                });
            }
            if (!folders.ContainsKey(folder) || (moving && !folders.ContainsKey(destination)))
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
                await SearchCommandAsync("UID SEARCH X-GM-RAW \"" + CategoryQuery(category) + "\"", uid =>
                {
                    newest.Enqueue(uid);
                    if (newest.Count > wanted) newest.Dequeue();
                });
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
            var result = new MailboxPage { UidValidity = validity };
            long before = long.MaxValue;
            if (!string.IsNullOrEmpty(beforeId))
            {
                if (!beforeId.StartsWith(folder + ":", StringComparison.Ordinal))
                    throw new IOException("The mailbox changed. Refresh the mailbox.");
                var cursorParts = beforeId.Split(':');
                if (cursorParts.Length == 3 && cursorParts[1] != validity)
                    throw new MailboxUidValidityChangedException(folder, validity);
                before = long.Parse(CheckId(beforeId), CultureInfo.InvariantCulture);
            }
            if (count == 0 || before <= 1) return result;
            int wanted = Math.Max(1, Math.Min(25, pageSize));
            var newest = new SortedSet<long>();
            string criteria = before == long.MaxValue ? "ALL" :
                "UID 1:" + (before - 1).ToString(CultureInfo.InvariantCulture);
            if (!string.IsNullOrEmpty(category)) criteria += " X-GM-RAW \"" + CategoryQuery(category) + "\"";
            // Keep only one page plus a lookahead UID, including if a server
            // returns UIDs out of order. The response itself is streamed.
            await SearchCommandAsync("UID SEARCH " + criteria, uid =>
            {
                if (uid < before) newest.Add(uid);
                if (newest.Count > wanted + 1) newest.Remove(newest.Min);
            });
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

        // One bounded round trip per account: EXAMINE INBOX, explicit STATUS for
        // unread/UIDNEXT/UIDVALIDITY, then (only for a trusted incremental run)
        // SEARCH for UIDs after the high-water mark and FETCH the newest 25
        // previews. A first run or a UIDVALIDITY change returns status only, so
        // historical mail is never reported as new.
        internal async Task<InboxSyncSnapshot> SyncInboxAsync(MailAccount account,
            string expectedUidValidity, long afterUid, int limit = 25)
        {
            await OpenAsync(account, "INBOX", false);
            var snapshot = new InboxSyncSnapshot { UidValidity = validity };
            await CommandAsync("STATUS \"INBOX\" (UNSEEN UIDNEXT UIDVALIDITY)", (line, data) =>
            {
                if (data != null || !line.StartsWith("* STATUS", StringComparison.OrdinalIgnoreCase)) return;
                var unseen = Regex.Match(line, @"\bUNSEEN\s+(\d+)", RegexOptions.IgnoreCase);
                if (unseen.Success)
                    snapshot.UnreadCount = (int)Math.Min(int.MaxValue,
                        long.Parse(unseen.Groups[1].Value, CultureInfo.InvariantCulture));
                var uidNext = Regex.Match(line, @"\bUIDNEXT\s+(\d+)", RegexOptions.IgnoreCase);
                if (uidNext.Success)
                    snapshot.UidNext = long.Parse(uidNext.Groups[1].Value, CultureInfo.InvariantCulture);
                var uidValidity = Regex.Match(line, @"\bUIDVALIDITY\s+(\d+)", RegexOptions.IgnoreCase);
                if (uidValidity.Success) snapshot.UidValidity = uidValidity.Groups[1].Value;
            });
            if (string.IsNullOrEmpty(snapshot.UidValidity))
                throw new IOException("Gmail did not identify the mailbox.");
            // Preview IDs use the STATUS validity, which is authoritative even if
            // the mailbox was recreated between EXAMINE and STATUS.
            validity = snapshot.UidValidity;

            bool baseline = string.IsNullOrEmpty(expectedUidValidity) ||
                !string.Equals(expectedUidValidity, snapshot.UidValidity, StringComparison.Ordinal);
            
            // Force baseline if stored high-water mark exceeds or equals UIDNEXT (possible
            // after mailbox reset, UID wrap, or clock skew). This prevents missing new
            // messages when the server's UIDNEXT is not monotonically increasing.
            if (!baseline && snapshot.UidNext > 0 && afterUid >= snapshot.UidNext)
            {
                baseline = true;
            }
            
            if (baseline)
            {
                snapshot.IsBaseline = true;
                return snapshot;
            }

            int wanted = Math.Max(1, Math.Min(25, limit));
            long first = afterUid > 0 ? afterUid + 1 : 1;
            var newest = new SortedSet<long>();
            int seen = 0;
            // Keep only the newest page worth of UIDs while streaming a long
            // absence; the full SEARCH line is never allocated on the phone.
            await SearchCommandAsync("UID SEARCH UID " + first.ToString(CultureInfo.InvariantCulture) + ":*", uid =>
            {
                if (uid <= afterUid) return;
                if (seen == 0 || uid < snapshot.FirstMatchedUid) snapshot.FirstMatchedUid = uid;
                if (seen < int.MaxValue) seen++;
                newest.Add(uid);
                if (newest.Count > wanted) newest.Remove(newest.Min);
            });
            snapshot.NewMessageCount = seen;
            if (newest.Count == 0) return snapshot;

            var fetched = await FetchSyncHeadersAsync("INBOX", string.Join(",", newest));
            // FetchSyncHeadersAsync sorts newest first for the mailbox; a sync
            // result keeps Gmail's ascending UID order instead.
            Array.Reverse(fetched);
            snapshot.NewMessages = fetched;
            if (fetched.Length > 0)
                snapshot.HighestFetchedUid = Uid(fetched[fetched.Length - 1].Id);
            return snapshot;
        }

        // Incremental notification sync only needs enough to identify a message
        // and render its tile preview. Fetch at most 8 KiB per arrival, never
        // a full body or attachments; the reader downloads those on demand.
        private async Task<Email[]> FetchSyncHeadersAsync(string folder, string uids)
        {
            var messages = new List<Email>();
            await CommandAsync("UID FETCH " + uids +
                " (UID FLAGS BODY.PEEK[]<0.8192>)", (line, data) =>
            {
                if (data == null) return;
                var uid = Regex.Match(line, @"\bUID (\d+)");
                if (!uid.Success) throw new IOException("Missing Gmail message ID.");
                var email = MailMime.Parse(data);
                email.Id = folder + ":" + validity + ":" + uid.Groups[1].Value;
                email.IsRead = line.IndexOf(@"\Seen", StringComparison.OrdinalIgnoreCase) >= 0;
                email.IsInTrash = folder == "TRASH";
                if (string.IsNullOrWhiteSpace(email.Body)) email.Snippet = string.Empty;
                email.Body = string.Empty;
                email.IsPartial = false;
                messages.Add(email);
            });
            messages.Sort((a, b) => Uid(b.Id).CompareTo(Uid(a.Id)));
            return messages.ToArray();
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

        internal Task TrashAsync(MailAccount account, string id) => MoveAsync(account, id, "TRASH");

        internal Task SpamAsync(MailAccount account, string id) => MoveAsync(account, id, "SPAM");

        private async Task MoveAsync(MailAccount account, string id, string destination)
        {
            string folder = id.Split(':')[0];
            if (folder == destination) throw new InvalidOperationException("Already in destination folder.");
            await OpenAsync(account, folder, true, destination: destination);
            string uid = CheckId(id);
            if (canMove)
                await CommandAsync("UID MOVE " + uid + " " + folders[destination]);
            else
                await CommandAsync("UID STORE " + uid + " +X-GM-LABELS (" + folders[destination] + ")");
        }

        public void Dispose() => wire.Dispose();
    }
}
