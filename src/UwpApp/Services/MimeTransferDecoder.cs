using System;
using System.IO;
using System.Text;

namespace GmailMobile.Services
{
    // Incremental transfer decoding. State survives arbitrary network boundaries.
    internal sealed class MimeTransferDecoder
    {
        private readonly string encoding;
        private readonly Action<byte[], int> consume;
        private readonly StringBuilder pending = new StringBuilder(4);
        private readonly byte[] output = new byte[8192];
        private int count;
        private int base64Digits, base64Value, base64Padding;
        private bool base64Ended;

        internal MimeTransferDecoder(string encoding, Action<byte[], int> consume)
        {
            this.encoding = encoding.Trim().ToLowerInvariant();
            this.consume = consume;
            if (this.encoding != "" && this.encoding != "7bit" && this.encoding != "8bit" &&
                this.encoding != "binary" && this.encoding != "base64" && this.encoding != "quoted-printable")
                throw new InvalidDataException("Unsupported transfer encoding: " + this.encoding);
        }

        private void Emit(byte b)
        {
            output[count++] = b;
            if (count == output.Length) Flush();
        }
        private void Flush()
        {
            if (count == 0) return;
            consume(output, count);
            count = 0;
        }
        internal void Write(string data)
        {
            foreach (char c in data)
            {
                if (encoding == "base64")
                {
                    DecodeBase64(c);
                }
                else if (encoding == "quoted-printable")
                {
                    if (pending.Length == 0)
                    {
                        if (c == '=') pending.Append(c);
                        else Emit((byte)c);
                    }
                    else
                    {
                        pending.Append(c);
                        if (pending.ToString() == "=\n" || pending.ToString() == "=\r\n") pending.Clear();
                        else if (pending.Length == 3)
                        {
                            byte value;
                            if (byte.TryParse(pending.ToString(1, 2), System.Globalization.NumberStyles.HexNumber,
                                System.Globalization.CultureInfo.InvariantCulture, out value)) Emit(value);
                            else foreach (char item in pending.ToString()) Emit((byte)item);
                            pending.Clear();
                        }
                    }
                }
                else Emit((byte)c);
            }
            Flush();
        }
        // Image attachments are normally Base64. Decode directly into the
        // reusable output buffer instead of allocating a string and byte[] for
        // every four encoded characters (hundreds of thousands per image).
        private void DecodeBase64(char c)
        {
            if (char.IsWhiteSpace(c)) return;
            if (base64Ended) throw new FormatException("Data after Base64 padding.");
            int value;
            if (c == '=')
            {
                if (base64Digits < 2 || ++base64Padding > 2) throw new FormatException("Invalid Base64 padding.");
                value = 0;
            }
            else
            {
                if (base64Padding != 0) throw new FormatException("Invalid Base64 padding.");
                if (c >= 'A' && c <= 'Z') value = c - 'A';
                else if (c >= 'a' && c <= 'z') value = c - 'a' + 26;
                else if (c >= '0' && c <= '9') value = c - '0' + 52;
                else if (c == '+') value = 62;
                else if (c == '/') value = 63;
                else throw new FormatException("Invalid Base64 character.");
            }
            base64Value = (base64Value << 6) | value;
            if (++base64Digits != 4) return;
            Emit((byte)(base64Value >> 16));
            if (base64Padding < 2) Emit((byte)(base64Value >> 8));
            if (base64Padding == 0) Emit((byte)base64Value);
            base64Ended = base64Padding != 0;
            base64Digits = base64Value = base64Padding = 0;
        }
        internal void Finish()
        {
            if (encoding == "base64" && base64Digits > 0)
            {
                if (base64Digits == 1) throw new FormatException("Incomplete Base64 quartet.");
                while (base64Digits != 0) DecodeBase64('=');
            }
            if (pending.Length > 0)
            {
                foreach (char c in pending.ToString()) Emit((byte)c);
                pending.Clear();
            }
            Flush();
        }
    }
}
