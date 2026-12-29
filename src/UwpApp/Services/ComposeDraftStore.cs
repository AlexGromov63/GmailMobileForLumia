using System;
using System.IO;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Threading.Tasks;
using Windows.Storage;

namespace GmailMobile.Services
{
    internal sealed class ComposeDraftContent
    {
        internal string To { get; set; }
        internal string Subject { get; set; }
        internal string Body { get; set; }
    }

    // Account-named draft persistence with all-or-nothing decoding. A damaged
    // legacy draft is never trimmed, partially returned, or replaced implicitly.
    internal static class ComposeDraftStore
    {
        private const int MaxDraftBytes = 1024 * 1024;

        [DataContract]
        private sealed class DraftDto
        {
            [DataMember(Name = "draft_to")] public string To { get; set; }
            [DataMember(Name = "draft_subject")] public string Subject { get; set; }
            [DataMember(Name = "draft_body")] public string Body { get; set; }
        }

        internal static async Task<ComposeDraftContent> LoadAsync(string fileName, int maxBodyChars)
        {
            StorageFile file;
            try { file = await ApplicationData.Current.LocalFolder.GetFileAsync(fileName).AsTask().ConfigureAwait(false); }
            catch (FileNotFoundException) { return null; }

            byte[] bytes;
            using (var input = await file.OpenStreamForReadAsync().ConfigureAwait(false))
            using (var memory = new MemoryStream())
            {
                var buffer = new byte[8192];
                while (true)
                {
                    int read = await input.ReadAsync(buffer, 0, buffer.Length).ConfigureAwait(false);
                    if (read <= 0) break;
                    if (memory.Length + read > MaxDraftBytes)
                        throw new InvalidDataException("The saved draft is too large.");
                    memory.Write(buffer, 0, read);
                }
                if (memory.Length > MaxDraftBytes)
                    throw new InvalidDataException("This draft is too large to restore.");
                bytes = memory.ToArray();
            }
            if (bytes.Length == 0) throw new InvalidDataException("The saved draft is empty.");

            DraftDto dto;
            using (var memory = new MemoryStream(bytes, false))
                dto = new DataContractJsonSerializer(typeof(DraftDto)).ReadObject(memory) as DraftDto;
            if (dto == null || dto.To == null || dto.Subject == null || dto.Body == null)
                throw new InvalidDataException("The saved draft is incomplete.");
            if (maxBodyChars >= 0 && dto.Body.Length > maxBodyChars)
                throw new InvalidDataException("The saved draft exceeds the composer limit.");
            return new ComposeDraftContent { To = dto.To, Subject = dto.Subject, Body = dto.Body };
        }

        internal static async Task SaveAsync(string fileName, ComposeDraftContent content, int maxBodyChars)
        {
            if (content == null) throw new ArgumentNullException(nameof(content));
            if (content.To == null || content.Subject == null || content.Body == null)
                throw new InvalidDataException("The draft is incomplete.");
            if (maxBodyChars >= 0 && content.Body.Length > maxBodyChars)
                throw new InvalidDataException("The draft exceeds the composer limit.");

            byte[] bytes;
            using (var memory = new MemoryStream())
            {
                new DataContractJsonSerializer(typeof(DraftDto)).WriteObject(memory, new DraftDto
                {
                    To = content.To,
                    Subject = content.Subject,
                    Body = content.Body
                });
                if (memory.Length > MaxDraftBytes)
                    throw new InvalidDataException("This draft is too large to restore.");
                bytes = memory.ToArray();
            }

            var folder = ApplicationData.Current.LocalFolder;
            var target = await folder.CreateFileAsync(fileName,
                CreationCollisionOption.OpenIfExists).AsTask().ConfigureAwait(false);
            StorageFile temporary = null;
            try
            {
                temporary = await folder.CreateFileAsync(fileName + ".tmp",
                    CreationCollisionOption.GenerateUniqueName).AsTask().ConfigureAwait(false);
                using (var output = await temporary.OpenStreamForWriteAsync().ConfigureAwait(false))
                {
                    output.SetLength(0);
                    await output.WriteAsync(bytes, 0, bytes.Length).ConfigureAwait(false);
                    await output.FlushAsync().ConfigureAwait(false);
                }
                await temporary.CopyAndReplaceAsync(target).AsTask().ConfigureAwait(false);
            }
            finally
            {
                if (temporary != null)
                {
                    try { await temporary.DeleteAsync().AsTask().ConfigureAwait(false); }
                    catch (Exception) { }
                }
            }
        }

        internal static async Task ClearAsync(string fileName)
        {
            try
            {
                var file = await ApplicationData.Current.LocalFolder.GetFileAsync(fileName).AsTask().ConfigureAwait(false);
                await file.DeleteAsync().AsTask().ConfigureAwait(false);
            }
            catch (FileNotFoundException) { }
        }
    }
}
