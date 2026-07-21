using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace ILocalizer
{
    public static class StringEscapeExtension
    {
        public static string ToEscapedLiteral(this string s, bool addQuotes = true)
        {
            var sb = new StringBuilder();

            if (addQuotes)
                sb.Append('"');

            foreach (var c in s)
            {
                if ((int)c < 0x20)
                {
                    switch (c)
                    {
                        case '\a': sb.Append(@"\a"); break;
                        case '\b': sb.Append(@"\b"); break;
                        case '\f': sb.Append(@"\f"); break;
                        case '\n': sb.Append(@"\n"); break;
                        case '\r': sb.Append(@"\r"); break;
                        case '\t': sb.Append(@"\t"); break;
                        case '\v': sb.Append(@"\v"); break;
                        default:
                            sb.Append($@"\u{(int)c:X4}");
                            break;
                    }
                }
                else if (c == '\\' || c == '"')
                {
                    sb.Append('\\');
                    sb.Append(c);
                }
                else
                    sb.Append(c);
            }

            if (addQuotes)
                sb.Append('"');

            return sb.ToString();
        }
    }
}
