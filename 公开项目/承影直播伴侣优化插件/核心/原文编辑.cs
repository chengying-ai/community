using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;

namespace Chengying
{
    // 仅记录字段所在的区间。未选择的数字、转义、空白、字段顺序不参与重新序列化。
    internal sealed class JsonPart
    {
        internal char Kind { get; private set; }
        internal string Value { get; private set; }
        internal string Name { get; private set; }
        internal int Start { get; private set; }
        internal int End { get; private set; }
        internal int MemberStart { get; private set; }
        internal List<JsonPart> Children { get; private set; }
        private string origin;
        private Dictionary<string, JsonPart> fields;

        internal JsonPart this[string key]
        {
            get
            {
                JsonPart child;
                return key != null && fields != null && fields.TryGetValue(key, out child) ? child : null;
            }
        }

        internal static JsonPart Parse(string json)
        {
            if (String.IsNullOrEmpty(json) || json.Length > 32 * 1024 * 1024)
                throw new InvalidDataException("配置为空或超过 32 Mi 个字符。");
            return new Reader(json).Read();
        }

        internal static string Quote(string value)
        {
            if (value == null) throw new ArgumentNullException("value");
            var sb = new StringBuilder("\"");
            foreach (char c in value)
            {
                if (c == '"' || c == '\\') sb.Append('\\').Append(c);
                else if (c < 32 || Char.IsSurrogate(c))
                    sb.Append("\\u").Append(((int)c).ToString("x4", CultureInfo.InvariantCulture));
                else sb.Append(c);
            }
            return sb.Append('"').ToString();
        }

        internal static string Replace(string json, IDictionary<JsonPart, string> changes)
        {
            var spans = new List<Edit>();
            foreach (var pair in changes)
            {
                if (!Object.ReferenceEquals(pair.Key.origin, json))
                    throw new InvalidDataException("字段与当前原文不一致，请重新检查。");
                Parse(pair.Value);
                spans.Add(new Edit(pair.Key.Start, pair.Key.End, pair.Value));
            }
            return Apply(json, spans);
        }

        internal sealed class Edit
        {
            internal readonly int From, To;
            internal readonly string Text;
            internal Edit(int from, int to, string text) { From = from; To = to; Text = text; }
        }

        internal static string Apply(string json, List<Edit> spans)
        {
            spans.Sort((a, b) => a.From.CompareTo(b.From));
            var output = new StringBuilder(json.Length);
            int last = 0;
            foreach (var span in spans)
            {
                if (span.From < last || span.To <= span.From || span.To > json.Length)
                    throw new InvalidDataException("改动区间有冲突，没有保存。");
                output.Append(json, last, span.From - last).Append(span.Text);
                last = span.To;
            }
            string result = output.Append(json, last, json.Length - last).ToString();
            Parse(result);
            return result;
        }

        private sealed class Reader
        {
            private static readonly Regex Scalar = new Regex(
                @"\G(?:true|false|null|-?(?:0|[1-9][0-9]*)(?:\.[0-9]+)?(?:[eE][+-]?[0-9]+)?)",
                RegexOptions.CultureInvariant);
            private readonly string text;
            private int pos, count;

            internal Reader(string text) { this.text = text; }
            private InvalidDataException Error()
            {
                return new InvalidDataException("JSON 格式不正确，字符位置 " + (pos + 1) + "。");
            }

            internal JsonPart Read()
            {
                Space();
                var root = Item(0, null, pos);
                Space();
                if (pos != text.Length) throw Error();
                return root;
            }

            private void Space()
            {
                while (pos < text.Length && " \t\r\n".IndexOf(text[pos]) >= 0) pos++;
            }

            private bool Take(char c)
            {
                if (pos >= text.Length || text[pos] != c) return false;
                pos++;
                return true;
            }

            private string ReadString()
            {
                if (!Take('"')) throw Error();
                int begin = pos;
                StringBuilder result = null;
                while (pos < text.Length)
                {
                    char c = text[pos++];
                    if (c < 32) throw Error();
                    if (c == '"' && result == null) return text.Substring(begin, pos - 1 - begin);
                    if (c != '"' && c != '\\') continue;
                    if (result == null) result = new StringBuilder();
                    result.Append(text, begin, pos - 1 - begin);
                    if (c == '"') return result.ToString();
                    if (pos >= text.Length) throw Error();
                    c = text[pos++];
                    if (c == 'u')
                    {
                        ushort code;
                        if (pos + 4 > text.Length || !UInt16.TryParse(text.Substring(pos, 4),
                            NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out code))
                            throw Error();
                        result.Append((char)code);
                        pos += 4;
                    }
                    else
                    {
                        int index = "\"\\/bfnrt".IndexOf(c);
                        if (index < 0) throw Error();
                        result.Append("\"\\/\b\f\n\r\t"[index]);
                    }
                    begin = pos;
                }
                throw Error();
            }

            private JsonPart Item(int depth, string key, int memberStart)
            {
                if (depth > 96 || ++count > 350000)
                    throw new InvalidDataException("JSON 嵌套超过 96 层或字段数量超过 35 万。");
                if (pos >= text.Length) throw Error();
                char c = text[pos];
                var node = new JsonPart { Name = key, Start = pos, MemberStart = memberStart,
                    origin = text, Kind = c, Children = new List<JsonPart>() };
                if (c == '"') node.Value = ReadString();
                else if (c == '{' || c == '[')
                {
                    pos++;
                    bool obj = c == '{';
                    char close = obj ? '}' : ']';
                    if (obj) node.fields = new Dictionary<string, JsonPart>(StringComparer.Ordinal);
                    Space();
                    if (!Take(close))
                    {
                        do
                        {
                            Space();
                            int start = pos;
                            string name = null;
                            if (obj)
                            {
                                name = ReadString();
                                if (node.fields.ContainsKey(name))
                                    throw new InvalidDataException("JSON 存在重复字段，请重新选择文件。");
                                Space();
                                if (!Take(':')) throw Error();
                                Space();
                            }
                            var child = Item(depth + 1, name, start);
                            if (obj) node.fields.Add(name, child);
                            node.Children.Add(child);
                            Space();
                        } while (Take(','));
                        if (!Take(close)) throw Error();
                    }
                }
                else
                {
                    Match m = Scalar.Match(text, pos);
                    if (!m.Success) throw Error();
                    node.Value = m.Value;
                    if (c == '-' || (c >= '0' && c <= '9')) node.Kind = '#';
                    pos += m.Length;
                }
                node.End = pos;
                return node;
            }
        }
    }
}
