using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using VailITNotes.Core.Data;

namespace VailITNotes.Core.Search;

/// <summary>Options that apply to the whole query.</summary>
public sealed record QueryOptions(bool MatchCase = false, bool WholeWords = false);

/// <summary>Where a piece of text was found.</summary>
public enum HitField { Title, Body }

public readonly record struct Hit(HitField Field, int Start, int Length);

/// <summary>A query could not be read. <see cref="Position"/> is where in the query text.</summary>
public sealed class QueryParseException(string message, int position) : Exception(message)
{
    public int Position { get; } = position;
}

/// <summary>
/// The advanced search language. Examples:
/// <code>
/// budget AND (q3 OR q4) -draft
/// "exact phrase"   /inv-\d{4}/i   te?t   inv*
/// title:plan   body:/todo.*/   tag:work   tag:none
/// modified:&gt;2026-06-01   created:2026   modified:7d   created:2026-01..2026-03
/// is:pinned   is:archived   is:synced   is:local   is:conflict   is:untitled   is:tagged
/// near(invoice, paid, 10)
/// </code>
/// Words next to each other must all match (AND). OR, NOT and AND must be in capitals;
/// "-word" also means NOT. Text matching ignores case unless the Match case option is on;
/// a regular expression can say /.../i (ignore case) or /.../c (match case).
/// </summary>
public sealed class NoteQuery
{
    private readonly QueryNode _root;

    private NoteQuery(QueryNode root, string text)
    {
        _root = root;
        Text = text;
    }

    public string Text { get; }

    /// <summary>True if the query is empty (matches every note).</summary>
    public bool IsEmpty => _root is AllNode;

    /// <exception cref="QueryParseException">The query has a mistake.</exception>
    public static NoteQuery Parse(string text, QueryOptions? options = null)
    {
        options ??= new QueryOptions();
        var parser = new Parser(Tokenizer.Tokenize(text), options);
        QueryNode root = parser.ParseAll();
        return new NoteQuery(root, text);
    }

    /// <summary>True if the document matches. Hits (for highlighting) are added to <paramref name="hits"/>.</summary>
    public bool Matches(SearchDocument doc, List<Hit> hits)
    {
        var ctx = new EvalContext(doc);
        var found = new List<Hit>();
        bool ok = _root.Eval(ctx, found);
        if (ok)
            hits.AddRange(found);
        return ok;
    }

    public bool Matches(SearchDocument doc) => Matches(doc, []);

    // ================================================================ evaluation

    private sealed class EvalContext(SearchDocument doc)
    {
        private string[]? _words;
        private int[]? _wordStarts;

        public SearchDocument Doc { get; } = doc;
        public string Title { get; } = doc.DisplayTitle;

        public (string[] Words, int[] Starts) Words()
        {
            if (_words is null)
            {
                var words = new List<string>();
                var starts = new List<int>();
                foreach (Match m in WordRegex.Matches(Doc.Body))
                {
                    words.Add(m.Value);
                    starts.Add(m.Index);
                }
                _words = words.ToArray();
                _wordStarts = starts.ToArray();
            }
            return (_words, _wordStarts!);
        }
    }

    private static readonly Regex WordRegex = new(@"[\p{L}\p{N}_'’-]+", RegexOptions.Compiled);
    private static readonly TimeSpan RegexTimeout = TimeSpan.FromSeconds(1);

    private abstract class QueryNode
    {
        public abstract bool Eval(EvalContext ctx, List<Hit> hits);
    }

    private sealed class AllNode : QueryNode
    {
        public override bool Eval(EvalContext ctx, List<Hit> hits) => true;
    }

    private sealed class AndNode(List<QueryNode> children) : QueryNode
    {
        public override bool Eval(EvalContext ctx, List<Hit> hits)
        {
            int before = hits.Count;
            foreach (QueryNode c in children)
            {
                if (!c.Eval(ctx, hits))
                {
                    hits.RemoveRange(before, hits.Count - before);
                    return false;
                }
            }
            return true;
        }
    }

    private sealed class OrNode(List<QueryNode> children) : QueryNode
    {
        public override bool Eval(EvalContext ctx, List<Hit> hits)
        {
            bool any = false;
            foreach (QueryNode c in children)
                any |= c.Eval(ctx, hits); // evaluate all, to highlight every alternative found
            return any;
        }
    }

    private sealed class NotNode(QueryNode child) : QueryNode
    {
        public override bool Eval(EvalContext ctx, List<Hit> hits) => !child.Eval(ctx, []);
    }

    private enum Scope { Any, Title, Body }

    /// <summary>A word, phrase, wildcard pattern or regular expression.</summary>
    private sealed class TextNode(Regex regex, Scope scope) : QueryNode
    {
        public override bool Eval(EvalContext ctx, List<Hit> hits)
        {
            bool found = false;
            if (scope is Scope.Any or Scope.Title)
                found |= Collect(ctx.Title, HitField.Title, hits);
            if (scope is Scope.Any or Scope.Body)
                found |= Collect(ctx.Doc.Body, HitField.Body, hits);
            if (!found && scope == Scope.Any)
                found = ctx.Doc.Props.Tags.Any(t => SafeIsMatch(regex, t));
            return found;
        }

        private bool Collect(string text, HitField field, List<Hit> hits)
        {
            bool found = false;
            try
            {
                int n = 0;
                for (Match m = regex.Match(text); m.Success; m = m.NextMatch())
                {
                    found = true;
                    if (m.Length > 0)
                        hits.Add(new Hit(field, m.Index, m.Length));
                    if (++n >= 2000)
                        break; // enough to highlight
                    if (m.Length == 0 && m.Index >= text.Length)
                        break;
                }
            }
            catch (RegexMatchTimeoutException)
            {
            }
            return found;
        }
    }

    private static bool SafeIsMatch(Regex r, string text)
    {
        try
        {
            return r.IsMatch(text);
        }
        catch (RegexMatchTimeoutException)
        {
            return false;
        }
    }

    private sealed class TagNode(Func<NoteProps, bool> test) : QueryNode
    {
        public override bool Eval(EvalContext ctx, List<Hit> hits) => test(ctx.Doc.Props);
    }

    private sealed class FlagNode(Func<SearchDocument, bool> test) : QueryNode
    {
        public override bool Eval(EvalContext ctx, List<Hit> hits) => test(ctx.Doc);
    }

    private sealed class DateNode(bool created, DateTime? fromLocal, DateTime? toLocalExclusive) : QueryNode
    {
        public override bool Eval(EvalContext ctx, List<Hit> hits)
        {
            DateTime t = (created ? ctx.Doc.CreatedUtc : ctx.Doc.ModifiedUtc).ToLocalTime();
            return (fromLocal is null || t >= fromLocal) && (toLocalExclusive is null || t < toLocalExclusive);
        }
    }

    /// <summary>Two words (or patterns) within a number of words of each other.</summary>
    private sealed class NearNode(Regex a, Regex b, int distance) : QueryNode
    {
        public override bool Eval(EvalContext ctx, List<Hit> hits)
        {
            (string[] words, int[] starts) = ctx.Words();
            var aPos = new List<int>();
            var bPos = new List<int>();
            for (int i = 0; i < words.Length; i++)
            {
                if (SafeIsMatch(a, words[i]))
                    aPos.Add(i);
                if (SafeIsMatch(b, words[i]))
                    bPos.Add(i);
            }
            bool found = false;
            foreach (int i in aPos)
            {
                foreach (int j in bPos)
                {
                    if (i == j || Math.Abs(i - j) > distance)
                        continue;
                    found = true;
                    int first = Math.Min(i, j), last = Math.Max(i, j);
                    int start = starts[first];
                    hits.Add(new Hit(HitField.Body, start, starts[last] + words[last].Length - start));
                }
            }
            return found;
        }
    }

    // ================================================================ tokens

    private enum TokenKind { Open, Close, And, Or, Not, Word, Phrase, Regex, Field, Near, End }

    private sealed record Token(TokenKind Kind, string Text, int Position, string Flags = "", string FieldName = "", Token? Value = null, IReadOnlyList<Token>? Args = null);

    private static class Tokenizer
    {
        private static readonly HashSet<string> Fields = new(StringComparer.OrdinalIgnoreCase)
        {
            "title", "body", "text", "tag", "tags", "created", "modified", "is",
            "pinned", "archived", "synced", "conflict",
        };

        public static List<Token> Tokenize(string text)
        {
            var tokens = new List<Token>();
            int i = 0;
            while (true)
            {
                while (i < text.Length && char.IsWhiteSpace(text[i]))
                    i++;
                if (i >= text.Length)
                    break;
                char c = text[i];
                int start = i;
                if (c == '(')
                {
                    tokens.Add(new Token(TokenKind.Open, "(", i++));
                }
                else if (c == ')')
                {
                    tokens.Add(new Token(TokenKind.Close, ")", i++));
                }
                else if (c == '|')
                {
                    i += i + 1 < text.Length && text[i + 1] == '|' ? 2 : 1;
                    tokens.Add(new Token(TokenKind.Or, "OR", start));
                }
                else if (c == '&')
                {
                    i += i + 1 < text.Length && text[i + 1] == '&' ? 2 : 1;
                    tokens.Add(new Token(TokenKind.And, "AND", start));
                }
                else if (c == '-' && i + 1 < text.Length && !char.IsWhiteSpace(text[i + 1]) && text[i + 1] != '-')
                {
                    tokens.Add(new Token(TokenKind.Not, "-", i++));
                }
                else if (c == '!' && i + 1 < text.Length && !char.IsWhiteSpace(text[i + 1]))
                {
                    tokens.Add(new Token(TokenKind.Not, "!", i++));
                }
                else
                {
                    tokens.Add(ReadTerm(text, ref i));
                }
            }
            tokens.Add(new Token(TokenKind.End, "", text.Length));
            return tokens;
        }

        private static Token ReadTerm(string text, ref int i)
        {
            int start = i;
            char c = text[i];
            if (c == '"')
                return ReadPhrase(text, ref i);
            if (c == '/')
                return ReadRegex(text, ref i);

            // near(a, b, 10)
            if (string.Compare(text, i, "near(", 0, 5, StringComparison.OrdinalIgnoreCase) == 0)
                return ReadNear(text, ref i);

            // field:value
            int colon = -1;
            int j = i;
            while (j < text.Length && !char.IsWhiteSpace(text[j]) && text[j] is not ('(' or ')' or '"' or '/'))
            {
                if (text[j] == ':' && colon < 0)
                {
                    colon = j;
                    break;
                }
                j++;
            }
            if (colon > i && Fields.Contains(text[i..colon]))
            {
                string field = text[i..colon].ToLowerInvariant();
                i = colon + 1;
                if (i >= text.Length || char.IsWhiteSpace(text[i]))
                    throw new QueryParseException($"Type what to look for after \"{field}:\".", i);
                Token value = text[i] switch
                {
                    '"' => ReadPhrase(text, ref i),
                    '/' => ReadRegex(text, ref i),
                    _ => ReadWord(text, ref i),
                };
                return new Token(TokenKind.Field, field, start, FieldName: field, Value: value);
            }

            Token word = ReadWord(text, ref i);
            return word.Text switch
            {
                "AND" => word with { Kind = TokenKind.And },
                "OR" => word with { Kind = TokenKind.Or },
                "NOT" => word with { Kind = TokenKind.Not },
                _ => word,
            };
        }

        private static Token ReadWord(string text, ref int i)
        {
            int start = i;
            while (i < text.Length && !char.IsWhiteSpace(text[i]) && text[i] is not ('(' or ')'))
                i++;
            return new Token(TokenKind.Word, text[start..i], start);
        }

        private static Token ReadPhrase(string text, ref int i)
        {
            int start = i;
            i++; // opening quote
            var sb = new StringBuilder();
            while (i < text.Length && text[i] != '"')
            {
                if (text[i] == '\\' && i + 1 < text.Length && text[i + 1] == '"')
                    i++;
                sb.Append(text[i++]);
            }
            if (i >= text.Length)
                throw new QueryParseException("A quote (\") is not closed.", start);
            i++; // closing quote
            return new Token(TokenKind.Phrase, sb.ToString(), start);
        }

        private static Token ReadRegex(string text, ref int i)
        {
            int start = i;
            i++; // opening slash
            var sb = new StringBuilder();
            while (i < text.Length && text[i] != '/')
            {
                if (text[i] == '\\' && i + 1 < text.Length)
                {
                    if (text[i + 1] == '/')
                    {
                        sb.Append('/');
                        i += 2;
                        continue;
                    }
                    sb.Append(text[i++]);
                }
                sb.Append(text[i++]);
            }
            if (i >= text.Length)
                throw new QueryParseException("A regular expression is not closed: end it with /.", start);
            i++; // closing slash
            int flagsStart = i;
            while (i < text.Length && char.IsAsciiLetter(text[i]))
                i++;
            string flags = text[flagsStart..i].ToLowerInvariant();
            foreach (char f in flags)
                if (f is not ('i' or 'c' or 's' or 'x'))
                    throw new QueryParseException($"Unknown regular expression option \"{f}\". Use i (ignore case), c (match case), s or x.", flagsStart);
            if (sb.Length == 0)
                throw new QueryParseException("The regular expression is empty.", start);
            return new Token(TokenKind.Regex, sb.ToString(), start, flags);
        }

        private static Token ReadNear(string text, ref int i)
        {
            int start = i;
            int close = text.IndexOf(')', i);
            if (close < 0)
                throw new QueryParseException("near( is not closed: write near(word, word, 10).", start);
            string inner = text[(i + 5)..close];
            i = close + 1;
            var args = new List<Token>();
            foreach (string part in inner.Split(','))
            {
                string p = part.Trim();
                int pi = 0;
                if (p.Length == 0)
                    continue;
                args.Add(p[0] switch
                {
                    '"' => ReadPhrase(p, ref pi),
                    '/' => ReadRegex(p, ref pi),
                    _ => new Token(TokenKind.Word, p, start),
                });
            }
            if (args.Count is < 2 or > 3)
                throw new QueryParseException("Write near(word, word) or near(word, word, 10).", start);
            return new Token(TokenKind.Near, "near", start, Args: args);
        }
    }

    // ================================================================ parser

    private sealed class Parser(List<Token> tokens, QueryOptions options)
    {
        private int _pos;

        private Token Peek => tokens[_pos];

        public QueryNode ParseAll()
        {
            if (Peek.Kind == TokenKind.End)
                return new AllNode();
            QueryNode node = ParseOr();
            if (Peek.Kind == TokenKind.Close)
                throw new QueryParseException("There is a ) without a matching (.", Peek.Position);
            if (Peek.Kind != TokenKind.End)
                throw new QueryParseException($"Unexpected \"{Peek.Text}\".", Peek.Position);
            return node;
        }

        private QueryNode ParseOr()
        {
            var parts = new List<QueryNode> { ParseAnd() };
            while (Peek.Kind == TokenKind.Or)
            {
                _pos++;
                parts.Add(ParseAnd());
            }
            return parts.Count == 1 ? parts[0] : new OrNode(parts);
        }

        private QueryNode ParseAnd()
        {
            var parts = new List<QueryNode> { ParseUnary() };
            while (true)
            {
                if (Peek.Kind == TokenKind.And)
                {
                    _pos++;
                    parts.Add(ParseUnary());
                }
                else if (Peek.Kind is TokenKind.Word or TokenKind.Phrase or TokenKind.Regex or TokenKind.Field
                         or TokenKind.Near or TokenKind.Open or TokenKind.Not)
                {
                    parts.Add(ParseUnary()); // words next to each other: all must match
                }
                else
                {
                    break;
                }
            }
            return parts.Count == 1 ? parts[0] : new AndNode(parts);
        }

        private QueryNode ParseUnary()
        {
            if (Peek.Kind == TokenKind.Not)
            {
                _pos++;
                return new NotNode(ParseUnary());
            }
            return ParsePrimary();
        }

        private QueryNode ParsePrimary()
        {
            Token t = Peek;
            switch (t.Kind)
            {
                case TokenKind.Open:
                {
                    _pos++;
                    if (Peek.Kind == TokenKind.Close)
                        throw new QueryParseException("The brackets ( ) are empty.", t.Position);
                    QueryNode inner = ParseOr();
                    if (Peek.Kind != TokenKind.Close)
                        throw new QueryParseException("A ( is not closed.", t.Position);
                    _pos++;
                    return inner;
                }
                case TokenKind.Word or TokenKind.Phrase or TokenKind.Regex:
                    _pos++;
                    return new TextNode(BuildRegex(t), Scope.Any);
                case TokenKind.Field:
                    _pos++;
                    return BuildField(t);
                case TokenKind.Near:
                    _pos++;
                    return BuildNear(t);
                case TokenKind.End:
                    throw new QueryParseException("The search ends too soon: something is missing after AND, OR or NOT.", t.Position);
                case TokenKind.Close:
                    throw new QueryParseException("There is a ) without a matching (.", t.Position);
                default:
                    throw new QueryParseException($"\"{t.Text}\" needs something to search for before it.", t.Position);
            }
        }

        // ---------------------------------------------------------------- terms

        private Regex BuildRegex(Token t, bool wholeValue = false)
        {
            bool ignoreCase = !options.MatchCase;
            string pattern;
            RegexOptions extra = RegexOptions.None;
            switch (t.Kind)
            {
                case TokenKind.Regex:
                    pattern = t.Text;
                    if (t.Flags.Contains('i'))
                        ignoreCase = true;
                    if (t.Flags.Contains('c'))
                        ignoreCase = false;
                    if (t.Flags.Contains('s'))
                        extra |= RegexOptions.Singleline;
                    if (t.Flags.Contains('x'))
                        extra |= RegexOptions.IgnorePatternWhitespace;
                    break;
                case TokenKind.Phrase:
                    // Any run of spaces or line breaks in the phrase matches any other.
                    pattern = string.Join(@"\s+", t.Text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Select(Regex.Escape));
                    if (pattern.Length == 0)
                        throw new QueryParseException("The quotes are empty.", t.Position);
                    pattern = WordBound(pattern, t.Text);
                    break;
                default:
                    pattern = t.Text.Contains('*') || t.Text.Contains('?')
                        ? GlobToRegex(t.Text)
                        : WordBound(Regex.Escape(t.Text), t.Text);
                    break;
            }
            if (wholeValue)
                pattern = "^(?:" + pattern + ")$";
            var opts = RegexOptions.Multiline | RegexOptions.CultureInvariant | extra;
            if (ignoreCase)
                opts |= RegexOptions.IgnoreCase;
            try
            {
                return new Regex(pattern, opts, RegexTimeout);
            }
            catch (ArgumentException ex)
            {
                throw new QueryParseException("The regular expression has a mistake: " + ex.Message, t.Position);
            }
        }

        private string WordBound(string pattern, string raw)
        {
            if (!options.WholeWords || raw.Length == 0)
                return pattern;
            string pre = char.IsLetterOrDigit(raw[0]) || raw[0] == '_' ? @"\b" : "";
            string post = char.IsLetterOrDigit(raw[^1]) || raw[^1] == '_' ? @"\b" : "";
            return pre + pattern + post;
        }

        /// <summary>* = any characters except spaces, ? = one character. Matches inside words too.</summary>
        private static string GlobToRegex(string glob)
        {
            var sb = new StringBuilder();
            foreach (char c in glob)
                sb.Append(c switch
                {
                    '*' => @"\S*",
                    '?' => @"\S",
                    _ => Regex.Escape(c.ToString()),
                });
            return sb.ToString();
        }

        private QueryNode BuildField(Token t)
        {
            Token v = t.Value!;
            switch (t.FieldName)
            {
                case "title":
                    return new TextNode(BuildRegex(v), Scope.Title);
                case "body" or "text":
                    return new TextNode(BuildRegex(v), Scope.Body);
                case "tag" or "tags":
                    return BuildTag(v);
                case "created" or "modified":
                    return BuildDate(t.FieldName == "created", v);
                case "is":
                    return BuildIs(v);
                default: // pinned:yes, archived:no, synced:yes, conflict:yes
                    bool yes = YesNo(v);
                    QueryNode flag = BuildIs(v with { Text = t.FieldName });
                    return yes ? flag : new NotNode(flag);
            }
        }

        private static bool YesNo(Token v) => v.Text.ToLowerInvariant() switch
        {
            "yes" or "y" or "true" or "1" or "on" => true,
            "no" or "n" or "false" or "0" or "off" => false,
            _ => throw new QueryParseException($"Use yes or no, not \"{v.Text}\".", v.Position),
        };

        private QueryNode BuildTag(Token v)
        {
            if (v.Kind == TokenKind.Word && v.Text.Equals("none", StringComparison.OrdinalIgnoreCase))
                return new TagNode(p => p.Tags.Count == 0);
            if (v.Kind == TokenKind.Word && !v.Text.Contains('*') && !v.Text.Contains('?'))
            {
                string tag = NoteProps.NormalizeTag(v.Text);
                return new TagNode(p => p.HasTag(tag));
            }
            Regex r = v.Kind == TokenKind.Regex ? BuildRegex(v) : BuildRegexForWholeTag(v);
            return new TagNode(p => p.Tags.Any(x => SafeIsMatch(r, x)));
        }

        private Regex BuildRegexForWholeTag(Token v) =>
            new("^(?:" + GlobToRegex(v.Text) + ")(/.*)?$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, RegexTimeout);

        private static QueryNode BuildIs(Token v) => v.Text.ToLowerInvariant() switch
        {
            "pinned" => new FlagNode(d => d.Props.Pinned),
            "archived" => new FlagNode(d => d.Props.Archived),
            "synced" => new FlagNode(d => d.Synced),
            "local" => new FlagNode(d => !d.Synced),
            "conflict" => new FlagNode(d => d.Conflict),
            "untitled" => new FlagNode(d => string.IsNullOrWhiteSpace(d.Title)),
            "tagged" => new FlagNode(d => d.Props.Tags.Count > 0),
            "version" or "history" => new FlagNode(d => d.VersionId is not null),
            _ => throw new QueryParseException(
                $"Unknown \"is:{v.Text}\". Use is:pinned, is:archived, is:synced, is:local, is:conflict, is:untitled or is:tagged.", v.Position),
        };

        private QueryNode BuildNear(Token t)
        {
            IReadOnlyList<Token> args = t.Args!;
            int distance = 10;
            if (args.Count == 3)
            {
                if (args[2].Kind != TokenKind.Word || !int.TryParse(args[2].Text, out distance) || distance < 1)
                    throw new QueryParseException("The last part of near(...) must be a number of words, such as 10.", t.Position);
            }
            return new NearNode(BuildRegex(args[0], wholeValue: args[0].Kind != TokenKind.Regex),
                                BuildRegex(args[1], wholeValue: args[1].Kind != TokenKind.Regex), distance);
        }

        // ---------------------------------------------------------------- dates

        private static QueryNode BuildDate(bool created, Token v)
        {
            string s = v.Text.Trim();
            string op = "=";
            foreach (string o in new[] { ">=", "<=", ">", "<", "=" })
            {
                if (s.StartsWith(o, StringComparison.Ordinal))
                {
                    op = o;
                    s = s[o.Length..];
                    break;
                }
            }

            int dots = s.IndexOf("..", StringComparison.Ordinal);
            if (dots >= 0)
            {
                (DateTime from, _) = DateRange(s[..dots], v.Position);
                (_, DateTime to) = DateRange(s[(dots + 2)..], v.Position);
                return new DateNode(created, from, to);
            }

            (DateTime start, DateTime end) = DateRange(s, v.Position);
            return op switch
            {
                ">" => new DateNode(created, end, null),
                ">=" => new DateNode(created, start, null),
                "<" => new DateNode(created, null, start),
                "<=" => new DateNode(created, null, end),
                _ => new DateNode(created, start, end),
            };
        }

        /// <summary>The local-time period a date value means: [start, end).</summary>
        private static (DateTime Start, DateTime End) DateRange(string s, int position)
        {
            DateTime today = DateTime.Today;
            s = s.Trim().ToLowerInvariant();
            switch (s)
            {
                case "today": return (today, today.AddDays(1));
                case "yesterday": return (today.AddDays(-1), today);
                case "week": return (today.AddDays(-6), today.AddDays(1));
                case "month": return (today.AddDays(-29), today.AddDays(1));
                case "year": return (today.AddDays(-364), today.AddDays(1));
            }
            if (s.Length >= 2 && int.TryParse(s[..^1], NumberStyles.None, CultureInfo.InvariantCulture, out int n) && n > 0)
            {
                int days = s[^1] switch { 'd' => n, 'w' => n * 7, 'm' => n * 30, 'y' => n * 365, _ => -1 };
                if (days > 0)
                    return (today.AddDays(1 - days), today.AddDays(1));
            }
            if (DateTime.TryParseExact(s, "yyyy", CultureInfo.InvariantCulture, DateTimeStyles.None, out DateTime y))
                return (y, y.AddYears(1));
            if (DateTime.TryParseExact(s, "yyyy-MM", CultureInfo.InvariantCulture, DateTimeStyles.None, out DateTime m))
                return (m, m.AddMonths(1));
            if (DateTime.TryParseExact(s, ["yyyy-MM-dd", "yyyy-M-d"], CultureInfo.InvariantCulture, DateTimeStyles.None, out DateTime d))
                return (d, d.AddDays(1));
            if (DateTime.TryParse(s, CultureInfo.CurrentCulture, DateTimeStyles.None, out DateTime any))
                return (any.Date, any.Date.AddDays(1));
            throw new QueryParseException(
                $"\"{s}\" is not a date. Use 2026, 2026-06, 2026-06-01, today, yesterday, week, month, or a number of days such as 7d.", position);
        }
    }
}
