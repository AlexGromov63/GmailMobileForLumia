using System;
using System.IO;
using System.Threading.Tasks;
using Windows.Storage;
using GmailMobile.Localization;

namespace GmailMobile.Services
{
    internal sealed class AttachmentTooLargeException : IOException
    {
        internal AttachmentTooLargeException() : base("The selected attachment exceeds the remaining attachment limit.") { }
    }

    public sealed class OutgoingAttachment
    {
        internal OutgoingAttachment(string name, string contentType, byte[] bytes)
        {
            Name = string.IsNullOrWhiteSpace(name) ? "attachment.bin" : name;
            ContentType = string.IsNullOrWhiteSpace(contentType) ? "application/octet-stream" : contentType;
            Bytes = bytes ?? throw new ArgumentNullException(nameof(bytes));
        }

        public string Name { get; }
        public string ContentType { get; }
        public long Size => Bytes.Length;
        internal byte[] Bytes { get; }
        public string DisplayName => Name + " \u2014 " + FormatSize(Size);

        internal static async Task<OutgoingAttachment> CreateAsync(StorageFile file, long maxBytes)
        {
            if (file == null) throw new ArgumentNullException(nameof(file));
            if (maxBytes < 0 || maxBytes > int.MaxValue)
                throw new ArgumentOutOfRangeException(nameof(maxBytes));
            var properties = await file.GetBasicPropertiesAsync().AsTask();
            // Reject from metadata before allocating or opening the picker file.
            // The stream is checked again below because a file can change after
            // this snapshot has been read.
            if (properties.Size > (ulong)maxBytes || properties.Size > int.MaxValue)
                throw new AttachmentTooLargeException();
            int expected = (int)properties.Size;
            var bytes = new byte[expected];
            using (var input = await file.OpenStreamForReadAsync())
            {
                int offset = 0;
                while (offset < expected)
                {
                    int read = await input.ReadAsync(bytes, offset, expected - offset);
                    if (read <= 0) throw new EndOfStreamException("Attachment changed while being read.");
                    offset += read;
                }
                // A growing picker source must not be silently truncated or
                // allowed to bypass the aggregate size cap.
                if (input.ReadByte() >= 0) throw new AttachmentTooLargeException();
            }
            return new OutgoingAttachment(file.Name, file.ContentType, bytes);
        }

        private static string FormatSize(long bytes)
        {
            var culture = AppStrings.Current.Culture;
            if (bytes < 1024) return bytes.ToString(culture) + " B";
            if (bytes < 1024 * 1024) return (bytes / 1024.0).ToString("0.#", culture) + " KB";
            return (bytes / (1024.0 * 1024.0)).ToString("0.#", culture) + " MB";
        }
    }
}
