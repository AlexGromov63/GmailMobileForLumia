using System;
using System.Collections.Generic;
using System.Text;

namespace GmailMobile.Helpers
{
    /// <summary>
    /// Minimal, allocation-conscious parser for a flat JSON array of strings,
    /// e.g. ["id|subject|from|snippet", ...]. Handles all JSON string escapes
    /// including \uXXXX, skips whitespace and tolerates malformed entries.
    /// Avoids System.Text.Json (not compatible with uap10.0.15063) and avoids
    /// per-char List growth by reusing one StringBuilder.
    /// </summary>
    public static class SimpleJson
    {
        private static readonly StringBuilder _sb = new StringBuilder(256);

        public static string[] ParseStringArray(string json)
        {
            var result = new List<string>(8);
            if (string.IsNullOrEmpty(json)) return result.ToArray();

            int i = json.IndexOf('[');
            if (i < 0) return result.ToArray();
            i++;

            while (i < json.Length)
            {
                char c = json[i];
                if (c == ' ' || c == ',' || c == '\r' || c == '\n' || c == '\t') { i++; continue; }
                if (c == ']') break;
                if (c != '"') { i++; continue; } // tolerate non-string tokens

                i++; // opening quote
                _sb.Length = 0;
                while (i < json.Length && json[i] != '"')
                {
                    if (json[i] == '\\' && i + 1 < json.Length)
                    {
                        char e = json[i + 1];
                        switch (e)
                        {
                            case 'n': _sb.Append('\n'); i += 2; break;
                            case 'r': _sb.Append('\r'); i += 2; break;
                            case 't': _sb.Append('\t'); i += 2; break;
                            case 'b': _sb.Append('\b'); i += 2; break;
                            case 'f': _sb.Append('\f'); i += 2; break;
                            case '"': _sb.Append('"'); i += 2; break;
                            case '\\': _sb.Append('\\'); i += 2; break;
                            case '/': _sb.Append('/'); i += 2; break;
                            case 'u':
                                if (i + 5 < json.Length && TryParseHex4(json, i + 2, out int code))
                                {
                                    _sb.Append((char)code);
                                    i += 6;
                                }
                                else { _sb.Append('u'); i += 2; }
                                break;
                            default: _sb.Append(e); i += 2; break;
                        }
                    }
                    else
                    {
                        _sb.Append(json[i]);
                        i++;
                    }
                }
                i++; // closing quote (or end)
                result.Add(_sb.ToString());
            }
            return result.ToArray();
        }

        /// <summary>Get a string value for a flat JSON key, e.g. GetString(json, "access_token").</summary>
        public static string GetString(string json, string key)
        {
            if (string.IsNullOrEmpty(json)) return null;
            string k = "\"" + key + "\"";
            int p = json.IndexOf(k, StringComparison.Ordinal);
            if (p < 0) return null;
            p = json.IndexOf(':', p + k.Length);
            if (p < 0) return null;
            p++;
            while (p < json.Length && (json[p] == ' ' || json[p] == '\t')) p++;
            if (p >= json.Length) return null;
            if (json[p] == '"')
            {
                p++;
                _sb.Length = 0;
                while (p < json.Length && json[p] != '"')
                {
                    if (json[p] == '\\' && p + 1 < json.Length)
                    {
                        char e = json[p + 1];
                        switch (e)
                        {
                            case 'n': _sb.Append('\n'); break;
                            case 'r': _sb.Append('\r'); break;
                            case 't': _sb.Append('\t'); break;
                            case '"': _sb.Append('"'); break;
                            case '\\': _sb.Append('\\'); break;
                            case 'u':
                                if (p + 5 < json.Length && TryParseHex4(json, p + 2, out int code))
                                { _sb.Append((char)code); p += 4; }
                                else _sb.Append('u');
                                break;
                            default: _sb.Append(e); break;
                        }
                        p += 2;
                    }
                    else { _sb.Append(json[p]); p++; }
                }
                return _sb.ToString();
            }
            // non-string value (number/bool/null)
            int end = p;
            while (end < json.Length && json[end] != ',' && json[end] != '}' && json[end] != ' ') end++;
            return json.Substring(p, end - p);
        }

        private static bool TryParseHex4(string s, int start, out int value)
        {
            value = 0;
            if (start + 4 > s.Length) return false;
            for (int k = 0; k < 4; k++)
            {
                char c = s[start + k];
                int d;
                if (c >= '0' && c <= '9') d = c - '0';
                else if (c >= 'a' && c <= 'f') d = c - 'a' + 10;
                else if (c >= 'A' && c <= 'F') d = c - 'A' + 10;
                else return false;
                value = (value << 4) | d;
            }
            return true;
        }
    }
}
