using System;
using System.Text;
using System.Web.Script.Serialization;

namespace VailITQuickDeploy.Core
{
    /// <summary>
    /// JSON for .NET Framework without NuGet packages: JavaScriptSerializer (System.Web.Extensions).
    /// It writes the same property names and enum numbers as System.Text.Json in the .NET 10 edition, so
    /// both editions read each other's files. It cannot indent, so Pretty() does that.
    /// (Many Framework projects use Newtonsoft.Json instead; this keeps the service dependency-free.)
    /// </summary>
    public static class Json
    {
        private static JavaScriptSerializer NewSerializer()
        {
            return new JavaScriptSerializer { MaxJsonLength = int.MaxValue, RecursionLimit = 64 };
        }

        public static string Serialize(object value, bool indent = true)
        {
            string json = NewSerializer().Serialize(value);
            return indent ? Pretty(json) : json;
        }

        public static T Deserialize<T>(string json)
        {
            return NewSerializer().Deserialize<T>(json);
        }

        /// <summary>Re-indents compact JSON (2 spaces), leaving string contents untouched.</summary>
        public static string Pretty(string json)
        {
            var sb = new StringBuilder(json.Length * 2);
            int depth = 0;
            bool inString = false, escaped = false;
            for (int i = 0; i < json.Length; i++)
            {
                char c = json[i];
                if (inString)
                {
                    sb.Append(c);
                    if (escaped) escaped = false;
                    else if (c == '\\') escaped = true;
                    else if (c == '"') inString = false;
                    continue;
                }
                switch (c)
                {
                    case '"':
                        inString = true;
                        sb.Append(c);
                        break;
                    case '{':
                    case '[':
                        // Keep empty {} and [] on one line.
                        if (i + 1 < json.Length && (json[i + 1] == '}' || json[i + 1] == ']')) { sb.Append(c).Append(json[++i]); break; }
                        sb.Append(c).AppendLine().Append(' ', ++depth * 2);
                        break;
                    case '}':
                    case ']':
                        sb.AppendLine().Append(' ', --depth * 2).Append(c);
                        break;
                    case ',':
                        sb.Append(c).AppendLine().Append(' ', depth * 2);
                        break;
                    case ':':
                        sb.Append(": ");
                        break;
                    default:
                        if (!char.IsWhiteSpace(c)) sb.Append(c);
                        break;
                }
            }
            return sb.ToString();
        }
    }
}
