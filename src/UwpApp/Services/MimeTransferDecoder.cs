using System;
using System.IO;

namespace GmailMobile.Services
{
    // Incremental transfer decoding. State survives arbitrary network boundaries.
    internal sealed class MimeTransferDecoder
    {
        private readonly string encoding;
        private readonly Action<byte[], int> consume;
        private int softBreak;
        private char quoted;
        private readonly byte[] output;
        private int count;
        private int base64Digits, base64Value, base64Padding;
        private bool base64Ended;

        internal MimeTransferDecoder(string encoding, Action<byte[], int> consume, int bufferSize = 8192)
        {
            this.encoding = encoding.Trim().ToLowerInvariant();
            this.consume = consume;
            output = new byte[Math.Max(1, Math.Min(8192, bufferSize))];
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
                else if (encoding == "quoted-printable") ReadQuoted(c);
                else Emit((byte)c);
            }
            Flush();
        }
        // Soft breaks belong to the transport. Remove them before interpreting
        // hex escapes, including a fold inside a pair in badly wrapped mail.
        private void ReadQuoted(char c)
        {
            if (softBreak != 0)
            {
                if (c == '\n') { softBreak = 0; return; }
                if (softBreak == 1 && c == '\r') { softBreak = 2; return; }
                ReadHex('=');
                if (softBreak == 2) ReadHex('\r');
                softBreak = 0;
            }
            if (c == '=') softBreak = 1;
            else ReadHex(c);
        }

        private static int Hex(char c)
        {
            if (c >= '0' && c <= '9') return c - '0';
            if (c >= 'a' && c <= 'f') return c - 'a' + 10;
            if (c >= 'A' && c <= 'F') return c - 'A' + 10;
            return -1;
        }

        private void ReadHex(char c)
        {
            if (quoted != 0)
            {
                int digit = Hex(c);
                if (digit >= 0)
                {
                    if (quoted == '=') { quoted = c; return; }
                    Emit((byte)(Hex(quoted) * 16 + digit));
                    quoted = (char)0;
                    return;
                }
                FlushQuoted();
            }
            if (c == '=') quoted = c;
            else Emit((byte)c);
        }

        private void FlushQuoted()
        {
            if (quoted == 0) return;
            Emit((byte)'=');
            if (quoted != '=') Emit((byte)quoted);
            quoted = (char)0;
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
            if (softBreak != 0)
            {
                ReadHex('=');
                if (softBreak == 2) ReadHex('\r');
                softBreak = 0;
            }
            FlushQuoted();
            Flush();
        }
    }
}
