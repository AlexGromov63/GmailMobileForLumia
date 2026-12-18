using System;
using System.IO;
using System.Threading.Tasks;
using Windows.Storage;
using GmailMobile.Localization;

namespace GmailMobile.Services
{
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

        internal static async Task<OutgoingAttachment> CreateAsync(StorageFile file)
        {
            if (file == null) throw new ArgumentNullException(nameof(file));
            var properties = await file.GetBasicPropertiesAsync().AsTask();
            if (properties.Size > int.MaxValue) throw new IOException("Attachment is too large.");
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
                // A growing picker source must not be silently truncated.
                if (input.ReadByte() >= 0) throw new IOException("Attachment changed while being read.");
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
