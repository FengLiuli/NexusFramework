using System;
using System.IO;
using System.Text;
using Luban.SimpleJSON;

namespace NexusFramework.Config
{
    /// <summary>文本数据源的定位、解码和 JSON 节点构建入口，不持有表状态。</summary>
    internal static class DataPackInput
    {
        private static readonly Encoding Utf8 = new UTF8Encoding(false, true);
        private static readonly Encoding Utf16Le = new UnicodeEncoding(false, false, true);
        private static readonly Encoding Utf16Be = new UnicodeEncoding(true, false, true);
        private static readonly Encoding Utf32Le = new UTF32Encoding(false, false, true);
        private static readonly Encoding Utf32Be = new UTF32Encoding(true, false, true);

        /// <summary>校验用于组成数据路径的包 ID 和数据名；不合法时抛出参数异常。</summary>
        internal static void ValidateLocator(DataPackId packId, string dataName)
        {
            if (packId.Value == null) throw new ArgumentException("Invalid data pack ID.", nameof(packId));
            if (!DataPackConventions.IsValidTableName(dataName))
                throw new ArgumentException("Invalid data name.", nameof(dataName));
        }

        /// <summary>从本地路径读取完整文本；按 BOM 选择严格解码器。文件 I/O 异常原样传播。</summary>
        /// <exception cref="FormatException">字节不能按选定编码解码。</exception>
        internal static string ReadFileText(string path)
        {
            var bytes = File.ReadAllBytes(path);
            var encoding = DetectEncoding(bytes);
            try
            {
                // 连同 BOM 解码，让语法读取器恰好只接受一个首部 BOM，且严格检查末尾不完整字节。
                return encoding.GetString(bytes);
            }
            catch (DecoderFallbackException ex)
            {
                throw new FormatException($"Invalid {encoding.WebName} encoding in '{path}' at byte {ex.Index + 1L}.", ex);
            }
        }

        /// <summary>从文件首部识别带 BOM 的 UTF-16/32；否则按 UTF-8（含可选 UTF-8 BOM）。</summary>
        private static Encoding DetectEncoding(byte[] bytes)
        {
            // UTF-32 LE 的首两字节也匹配 UTF-16 LE，故先检查四字节签名。
            if (bytes.Length >= 4)
            {
                if (bytes[0] == 0xFF && bytes[1] == 0xFE && bytes[2] == 0 && bytes[3] == 0) return Utf32Le;
                if (bytes[0] == 0 && bytes[1] == 0 && bytes[2] == 0xFE && bytes[3] == 0xFF) return Utf32Be;
            }
            if (bytes.Length >= 2)
            {
                if (bytes[0] == 0xFF && bytes[1] == 0xFE) return Utf16Le;
                if (bytes[0] == 0xFE && bytes[1] == 0xFF) return Utf16Be;
            }
            return Utf8;
        }

        /// <summary>从字符输入构建唯一的完整 JSON 值；保留 Luban 节点接口，语法错误带来源位置。</summary>
        /// <exception cref="FormatException">文本不符合 JSON 语法、成员重复或嵌套超限。</exception>
        internal static JSONNode Parse(string input, string location) => new JsonReader(input, location).ReadDocument();

        /// <summary>词法合法但不能精确转换为 Int32 的文本数字；仍保持 Luban 数值身份。</summary>
        internal sealed class NonInt32Number : JSONNumber
        {
            /// <summary>兼容 Luban 对一般数字的近似读取；列校验不以该近似值作整数判定。</summary>
            internal NonInt32Number(string literal) : base(literal) { }

            /// <summary>从已有近似值构造副本，同时保留非精确 Int32 标记。</summary>
            private NonInt32Number(double value) : base(value) { }

            /// <inheritdoc/>
            public override JSONNode Clone() => new NonInt32Number(AsDouble);
        }

        /// <summary>在原文本上顺序推进游标，边验证边构建 Luban 节点。</summary>
        private struct JsonReader
        {
            // 与旧入口保持相同的嵌套保护；根值深度为零。
            private const int MaxDepth = 128;
            private const char Bom = (char)0xFEFF;
            private readonly string mInput;
            private readonly string mLocation;
            private readonly int mStart;
            private int mPosition;

            /// <summary>游标位于开头，或跳过文档最前面的一个 BOM。</summary>
            internal JsonReader(string input, string location)
            {
                mInput = input;
                mLocation = location;
                mStart = input.Length > 0 && input[0] == Bom ? 1 : 0;
                mPosition = mStart;
            }

            /// <summary>读取根节点并检查其后只剩空白；不把 JSON null 转成 CLR null。</summary>
            internal JSONNode ReadDocument()
            {
                var root = ReadValue(0);
                SkipWhitespace();
                if (mPosition != mInput.Length) throw Invalid("Unexpected content after the root value.", mPosition);
                return root;
            }

            /// <summary>读取当前位置的单个值；按语法类型构造节点，非法输入抛出格式异常。</summary>
            private JSONNode ReadValue(int depth)
            {
                SkipWhitespace();
                if (depth > MaxDepth) throw Invalid("The maximum nesting depth was exceeded.", mPosition);
                if (mPosition == mInput.Length) throw Invalid("Expected a JSON value.", mPosition);
                return mInput[mPosition] switch
                {
                    '[' => ReadArray(depth),
                    '{' => ReadObject(depth),
                    '"' => new JSONString(ReadString()),
                    't' => ReadLiteral("true", new JSONBool(true)),
                    'f' => ReadLiteral("false", new JSONBool(false)),
                    'n' => ReadLiteral("null", JSONNull.CreateOrGet()),
                    _ => ReadNumber()
                };
            }

            /// <summary>读取数组及其元素，拒绝尾逗号和缺失分隔符。</summary>
            private JSONArray ReadArray(int depth)
            {
                mPosition++;
                var array = new JSONArray();
                SkipWhitespace();
                if (Take(']')) return array;
                do
                {
                    array.Add(ReadValue(depth + 1));
                    SkipWhitespace();
                    if (Take(']')) return array;
                } while (Take(','));
                throw Invalid("Expected ',' or ']'.", mPosition);
            }

            /// <summary>以解码后的精确键填充对象；重复成员在写入前拒绝。</summary>
            private JSONObject ReadObject(int depth)
            {
                mPosition++;
                var obj = new JSONObject();
                SkipWhitespace();
                if (Take('}')) return obj;
                do
                {
                    SkipWhitespace();
                    var keyPosition = mPosition;
                    var key = ReadString();
                    if (obj.HasKey(key)) throw Invalid("Duplicate object member.", keyPosition);
                    SkipWhitespace();
                    if (!Take(':')) throw Invalid("Expected ':' after the object member name.", mPosition);
                    obj.Add(key, ReadValue(depth + 1));
                    SkipWhitespace();
                    if (Take('}')) return obj;
                } while (Take(','));
                throw Invalid("Expected ',' or '}'.", mPosition);
            }

            /// <summary>解码双引号字符串；普通片段保留原 UTF-16 代码单元。</summary>
            private string ReadString()
            {
                if (!Take('"')) throw Invalid("Expected a quoted string.", mPosition);
                var segment = mPosition;
                StringBuilder decoded = null;
                while (mPosition < mInput.Length)
                {
                    var index = mPosition++;
                    var c = mInput[index];
                    if (c == '"')
                        return decoded == null ? mInput.Substring(segment, index - segment)
                            : decoded.Append(mInput, segment, index - segment).ToString();
                    if (c < ' ') throw Invalid("Unescaped control character in a string.", index);
                    if (c != '\\') continue;
                    // 正式导出中的普通字符串不分配构建器；只在遇到转义时复制片段。
                    decoded ??= new StringBuilder();
                    decoded.Append(mInput, segment, index - segment).Append(ReadEscape());
                    segment = mPosition;
                }
                throw Invalid("Unterminated string.", mPosition);
            }

            /// <summary>在反斜杠后读取一个合法转义并返回其字符。</summary>
            private char ReadEscape()
            {
                if (mPosition == mInput.Length) throw Invalid("Incomplete escape sequence.", mPosition);
                return mInput[mPosition++] switch
                {
                    '"' => '"', '\\' => '\\', '/' => '/',
                    'b' => '\b', 'f' => '\f', 'n' => '\n', 'r' => '\r', 't' => '\t',
                    'u' => ReadHexCodeUnit(),
                    _ => throw Invalid("Invalid escape sequence.", mPosition - 1)
                };
            }

            /// <summary>读取恰好四个十六进制字符，不对结果作归一化或去除 BOM。</summary>
            private char ReadHexCodeUnit()
            {
                var value = 0;
                for (var index = 0; index < 4; index++)
                {
                    if (mPosition == mInput.Length) throw Invalid("Incomplete Unicode escape.", mPosition);
                    var c = mInput[mPosition];
                    var digit = c switch
                    {
                        >= '0' and <= '9' => c - '0',
                        >= 'a' and <= 'f' => c - 'a' + 10,
                        >= 'A' and <= 'F' => c - 'A' + 10,
                        _ => throw Invalid("Invalid Unicode escape.", mPosition)
                    };
                    value = value * 16 + digit;
                    mPosition++;
                }
                return (char)value;
            }

            /// <summary>读取 JSON 数字，并在任何浮点投影之前判定其是否为精确 Int32。</summary>
            private JSONNumber ReadNumber()
            {
                var start = mPosition;
                var negative = Take('-');
                var digits = new NumberDigits();
                if (Take('0'))
                {
                    digits.Add('0', mPosition - 1);
                    if (HasDigit()) throw Invalid("Leading zero in a number.", mPosition);
                }
                else ReadMantissaDigits(ref digits);

                var integerDigits = digits.Count;
                if (Take('.')) ReadMantissaDigits(ref digits);
                var exponent = Take('e') || Take('E') ? ReadExponent() : 0L;
                return digits.TryGetInt32(mInput, digits.Count - integerDigits, exponent, negative, out var value)
                    ? new JSONNumber(value)
                    : new NonInt32Number(mInput.Substring(start, mPosition - start));
            }

            /// <summary>向尾数统计追加连续数字；整数部或小数部缺位时抛出格式异常。</summary>
            private void ReadMantissaDigits(ref NumberDigits digits)
            {
                if (!HasDigit()) throw Invalid("Expected a digit.", mPosition);
                do { digits.Add(mInput[mPosition], mPosition++); } while (HasDigit());
            }

            /// <summary>读取可带符号的十进制指数；超过可影响 Int32 的上限后饱和。</summary>
            private long ReadExponent()
            {
                var negative = Take('-');
                if (!negative) Take('+');
                if (!HasDigit()) throw Invalid("Expected an exponent digit.", mPosition);
                // 尾数小数位与尾零均至多为文本长度；超过此界的指数不可能被抵消。
                var limit = mInput.Length + 10L;
                var value = 0L;
                do { value = Math.Min(limit, value * 10 + mInput[mPosition++] - '0'); } while (HasDigit());
                return negative ? -value : value;
            }

            /// <summary>消费固定字面量并返回对应节点，任一字符不符时抛出格式异常。</summary>
            private JSONNode ReadLiteral(string literal, JSONNode node)
            {
                foreach (var c in literal)
                    if (!Take(c)) throw Invalid("Invalid JSON literal.", mPosition);
                return node;
            }

            /// <summary>仅当当前位置匹配时消费一个字符。</summary>
            private bool Take(char c)
            {
                if (mPosition == mInput.Length || mInput[mPosition] != c) return false;
                mPosition++;
                return true;
            }

            /// <summary>跳过 JSON 定义的四种空白，不跳过其他 Unicode 字符。</summary>
            private void SkipWhitespace()
            {
                while (mPosition < mInput.Length && mInput[mPosition] is ' ' or '\t' or '\r' or '\n') mPosition++;
            }

            /// <summary>当前位置是否有 ASCII 数字，不消费字符。</summary>
            private bool HasDigit() => mPosition < mInput.Length && mInput[mPosition] is >= '0' and <= '9';

            /// <summary>失败时才计算一基行列，且不将输入文本写入诊断。</summary>
            private FormatException Invalid(string reason, int position)
            {
                var line = 1L;
                var column = 1L;
                for (var index = mStart; index < position; index++)
                {
                    var c = mInput[index];
                    if (c == '\r' || (c == '\n' && (index == 0 || mInput[index - 1] != '\r')))
                    {
                        line++;
                        column = 1;
                    }
                    else if (c != '\n') column++;
                }
                return new FormatException($"Invalid JSON in '{mLocation}' at line {line}, column {column}: {reason}");
            }
        }

        /// <summary>按数字位统计尾数的非零区间；只有至多十位的整数候选才实际求值。</summary>
        private struct NumberDigits
        {
            private int mFirstIndex;
            private int mLastIndex;
            private int mFirstPosition;
            private int mLastPosition;

            /// <summary>已读取的总位数，不含小数点。</summary>
            internal int Count { get; private set; }

            /// <summary>记录一个数字位及其原文下标；内部用一基位序区分未遇到非零。</summary>
            internal void Add(char digit, int position)
            {
                Count++;
                if (digit == '0') return;
                if (mFirstIndex == 0)
                {
                    mFirstIndex = Count;
                    mFirstPosition = position;
                }
                mLastIndex = Count;
                mLastPosition = position;
            }

            /// <summary>用精确十进制位序和范围得到 Int32；非整数或越界返回 false。</summary>
            internal bool TryGetInt32(string input, int fractionLength, long exponent, bool negative, out int value)
            {
                value = 0;
                if (mFirstIndex == 0) return true;

                // 去尾零后，剩余非零区间乘以 10 的 scale 次方；负 scale 必有非零小数位。
                var scale = exponent - fractionLength + (Count - mLastIndex);
                var length = mLastIndex - mFirstIndex + 1;
                if (scale < 0 || length + scale > 10) return false;
                var magnitude = 0L;
                for (var index = mFirstPosition; index <= mLastPosition; index++)
                    if (input[index] != '.') magnitude = magnitude * 10 + input[index] - '0';
                for (var index = 0; index < scale; index++) magnitude *= 10;

                var signed = negative ? -magnitude : magnitude;
                if (signed < int.MinValue || signed > int.MaxValue) return false;
                value = (int)signed;
                return true;
            }
        }
    }
}
