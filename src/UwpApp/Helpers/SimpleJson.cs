using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace GmailMobile.Helpers
{
    /// <summary>
    /// Minimal JSON helper for uap10.0.15063 compatibility (no System.Text.Json).
    /// Fully thread-safe: all parsing state is kept in locals (no shared static
    /// StringBuilder), so it is safe to call from Task.Run on background threads.
    /// Supports flat key lookup plus a small recursive-descent parser producing
    /// Dictionary&lt;string, object&gt; / List&lt;object&gt; / string / double / bool / null.
    /// </summary>
    public static class SimpleJson
    {
        // -------------------------------------------------------------------
        // String array parsing (kept for backwards compatibility)
        // -------------------------------------------------------------------

        public static string[] ParseStringArray(string json)
        {
            var result = new List<string>(8);
            if (string.IsNullOrEmpty(json)) return result.ToArray();

            int i = json.IndexOf('[');
            if (i < 0) return result.ToArray();
            i++;

            var sb = new StringBuilder(256);
            while (i < json.Length)
            {
                char c = json[i];
                if (c == ' ' || c == ',' || c == '\r' || c == '\n' || c == '\t') { i++; continue; }
                if (c == ']') break;
                if (c != '"') { i++; continue; } // tolerate non-string tokens

                result.Add(ReadString(json, ref i, sb));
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
                return ReadString(json, ref p, new StringBuilder(128));
            }
            // non-string value (number/bool/null)
            int end = p;
            while (end < json.Length && json[end] != ',' && json[end] != '}' && json[end] != ' ') end++;
            return json.Substring(p, end - p);
        }

        /// <summary>Get an integer value for a flat JSON key (e.g. "expires_in":3600).</summary>
        public static int GetInt(string json, string key, int defaultValue = 0)
        {
            var s = GetString(json, key);
            if (string.IsNullOrEmpty(s)) return defaultValue;
            return int.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out int v) ? v : defaultValue;
        }

        // -------------------------------------------------------------------
        // Recursive-descent parser (objects, arrays, strings, numbers, bools)
        // -------------------------------------------------------------------

        public static object ParseValue(string json)
        {
            if (string.IsNullOrEmpty(json)) return null;
            int i = 0;
            return ParseValue(json, ref i);
        }

        public static Dictionary<string, object> ParseObject(string json)
        {
            return ParseValue(json) as Dictionary<string, object>;
        }

        public static List<object> ParseArray(string json)
        {
            return ParseValue(json) as List<object>;
        }

        private static object ParseValue(string json, ref int i)
        {
            SkipWhitespace(json, ref i);
            if (i >= json.Length) return null;

            char c = json[i];
            if (c == '{') return ParseObjectInternal(json, ref i);
            if (c == '[') return ParseArrayInternal(json, ref i);
            if (c == '"') return ReadString(json, ref i, new StringBuilder(128));
            if (c == 't') { Expect(json, ref i, "true"); return true; }
            if (c == 'f') { Expect(json, ref i, "false"); return false; }
            if (c == 'n') { Expect(json, ref i, "null"); return null; }
            return ParseNumber(json, ref i);
        }

        private static Dictionary<string, object> ParseObjectInternal(string json, ref int i)
        {
            var dict = new Dictionary<string, object>(StringComparer.Ordinal);
            i++; // '{'
            SkipWhitespace(json, ref i);
            if (i < json.Length && json[i] == '}') { i++; return dict; }

            while (i < json.Length)
            {
                SkipWhitespace(json, ref i);
                if (i >= json.Length || json[i] != '"') break;
                string key = ReadString(json, ref i, new StringBuilder(64));
                SkipWhitespace(json, ref i);
                if (i < json.Length && json[i] == ':') i++;
                object value = ParseValue(json, ref i);
                dict[key] = value;
                SkipWhitespace(json, ref i);
                if (i < json.Length && json[i] == ',') { i++; continue; }
                if (i < json.Length && json[i] == '}') { i++; break; }
                break;
            }
            return dict;
        }

        private static List<object> ParseArrayInternal(string json, ref int i)
        {
            var list = new List<object>();
            i++; // '['
            SkipWhitespace(json, ref i);
            if (i < json.Length && json[i] == ']') { i++; return list; }

            while (i < json.Length)
            {
                list.Add(ParseValue(json, ref i));
                SkipWhitespace(json, ref i);
                if (i < json.Length && json[i] == ',') { i++; continue; }
                if (i < json.Length && json[i] == ']') { i++; break; }
                break;
            }
            return list;
        }

        private static object ParseNumber(string json, ref int i)
        {
            int start = i;
            while (i < json.Length)
            {
                char c = json[i];
                if ((c >= '0' && c <= '9') || c == '-' || c == '+' || c == '.' || c == 'e' || c == 'E') i++;
                else break;
            }
            if (i == start) { i++; return null; } // skip unexpected token
            var text = json.Substring(start, i - start);
            return double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out double d) ? (object)d : null;
        }

        private static void Expect(string json, ref int i, string literal)
        {
            if (i + literal.Length <= json.Length &&
                string.CompareOrdinal(json, i, literal, 0, literal.Length) == 0)
                i += literal.Length;
        }

        private static void SkipWhitespace(string json, ref int i)
        {
            while (i < json.Length)
            {
                char c = json[i];
                if (c == ' ' || c == '\t' || c == '\r' || c == '\n') i++;
                else break;
            }
        }

        // -------------------------------------------------------------------
        // Low-level string reader shared by all entry points.
        // On entry i points at the opening quote; on exit it points just past
        // the closing quote (or end of input). sb is a caller-owned scratch
        // buffer (cleared here) so no state is shared between threads.
        // -------------------------------------------------------------------
        private static string ReadString(string json, ref int i, StringBuilder sb)
        {
            sb.Length = 0;
            i++; // opening quote
            while (i < json.Length && json[i] != '"')
            {
                if (json[i] == '\\' && i + 1 < json.Length)
                {
                    char e = json[i + 1];
                    switch (e)
                    {
                        case 'n': sb.Append('\n'); i += 2; break;
                        case 'r': sb.Append('\r'); i += 2; break;
                        case 't': sb.Append('\t'); i += 2; break;
                        case 'b': sb.Append('\b'); i += 2; break;
                        case 'f': sb.Append('\f'); i += 2; break;
                        case '"': sb.Append('"'); i += 2; break;
                        case '\\': sb.Append('\\'); i += 2; break;
                        case '/': sb.Append('/'); i += 2; break;
                        case 'u':
                            if (i + 5 < json.Length && TryParseHex4(json, i + 2, out int code))
                            {
                                sb.Append((char)code);
                                i += 6;
                            }
                            else { sb.Append('u'); i += 2; }
                            break;
                        default: sb.Append(e); i += 2; break;
                    }
                }
                else
                {
                    sb.Append(json[i]);
                    i++;
                }
            }
            i++; // closing quote (or end)
            return sb.ToString();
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
