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
                    if (char.IsWhiteSpace(c)) continue;
                    pending.Append(c);
                    if (pending.Length == 4)
                    {
                        foreach (byte b in Convert.FromBase64String(pending.ToString())) Emit(b);
                        pending.Clear();
                    }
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
        internal void Finish()
        {
            if (pending.Length > 0)
            {
                if (encoding == "base64")
                    foreach (byte b in Convert.FromBase64String(pending.ToString().PadRight(4, '='))) Emit(b);
                else foreach (char c in pending.ToString()) Emit((byte)c);
                pending.Clear();
            }
            Flush();
        }
    }
}
