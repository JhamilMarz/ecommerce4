using System.Text.RegularExpressions;

namespace Platform.Testing.Tests;

/// <summary>
/// Finds SQL that is not a constant text, by reading C# source. Two rules: the SQL given to a raw SQL API must be one
/// string literal or a <c>const</c> of the same file; and a literal that starts with an upper case SQL verb is never
/// concatenated or interpolated, so helpers that receive SQL are covered too. <c>FromSql</c> and <c>ExecuteSql</c>
/// turn interpolation into parameters and are allowed.
/// </summary>
internal static partial class SqlScanner
{
    /// <summary>Source text of each offending expression, with the white space collapsed.</summary>
    public static IReadOnlyList<string> Find(string source)
    {
        var (code, literals) = Mask(source);
        var found = new List<(int Start, int End)>();

        foreach (Match sink in Sink().Matches(code))
        {
            var (start, end) = Expression(code, sink.Index + sink.Length);
            var appends = sink.Value.EndsWith("+=", StringComparison.Ordinal);
            if (start < end && (appends || !IsConstant(code, code[start..end])))
            {
                found.Add((start, end));
            }
        }

        foreach (var (start, end) in literals)
        {
            if (found.Exists(span => start >= span.Start && end <= span.End)
                || !SqlStart().IsMatch(source[start..end]))
            {
                continue;
            }

            var before = code[..start].TrimEnd();
            var concatenated = before.EndsWith('+') || before.EndsWith("+=", StringComparison.Ordinal)
                || code[end..].TrimStart().StartsWith('+');
            // The prefix is written $@ or @$.
            var prefix = source.AsSpan(start, source.IndexOf('"', start) - start);
            var interpolated = prefix.Contains('$') && source[start..end].Contains('{', StringComparison.Ordinal);
            if (concatenated || (interpolated && !ParameterizedCall().IsMatch(before)))
            {
                found.Add((start, end));
            }
        }

        return [.. found.Select(span => Whitespace().Replace(source[span.Start..span.End], " "))];
    }

    private static bool IsConstant(string code, string expression) =>
        Literal().IsMatch(expression)
        || (Identifier().IsMatch(expression)
            && Regex.IsMatch(code, $@"\bconst\s+string\s+{Regex.Escape(expression)}\b"));

    /// <summary>The expression that starts at <paramref name="start"/>, without the surrounding white space.</summary>
    private static (int Start, int End) Expression(string code, int start)
    {
        var depth = 0;
        var end = start;
        for (; end < code.Length; end++)
        {
            var current = code[end];
            if (current is '(' or '[' or '{')
            {
                depth++;
            }
            else if (current is ')' or ']' or '}')
            {
                if (depth-- == 0)
                {
                    break;
                }
            }
            else if (depth == 0 && current is ',' or ';')
            {
                break;
            }
        }

        while (start < end && char.IsWhiteSpace(code[start]))
        {
            start++;
        }

        while (end > start && char.IsWhiteSpace(code[end - 1]))
        {
            end--;
        }

        return (start, end);
    }

    /// <summary>
    /// The source with comments blanked and the content of literals replaced, at the same positions, so that their
    /// text is never read as code; and the position of every string literal.
    /// </summary>
    private static (string Code, List<(int Start, int End)> Literals) Mask(string source)
    {
        var code = source.ToCharArray();
        var literals = new List<(int Start, int End)>();
        var index = 0;
        while (index < source.Length)
        {
            var rest = source.AsSpan(index);
            if (rest.StartsWith("//") || rest.StartsWith("/*"))
            {
                var line = rest[1] == '/';
                var length = line ? rest.IndexOf('\n') : rest.IndexOf("*/") + 2;
                length = length < 2 ? rest.Length : length;
                code.AsSpan(index, length).Fill(' ');
                index += length;
            }
            else if (rest[0] == '\'')
            {
                var end = index + 1;
                while (end < source.Length && source[end] != '\'')
                {
                    end += source[end] == '\\' ? 2 : 1;
                }

                code.AsSpan(index + 1, end - index - 1).Fill('x');
                index = end + 1;
            }
            else if (StringStart().Match(source, index) is { Success: true } opening)
            {
                var end = StringEnd(source, opening);
                var content = index + opening.Length;
                var closing = opening.Groups["quotes"].Length;
                if (closing != 2)
                {
                    code.AsSpan(content, end - closing - content).Fill('x');
                }

                literals.Add((index, end));
                index = end;
            }
            else
            {
                index++;
            }
        }

        return (new string(code), literals);
    }

    /// <summary>Position after the closing quote.</summary>
    private static int StringEnd(string source, Match opening)
    {
        var index = opening.Index + opening.Length;
        var quotes = opening.Groups["quotes"].Value;
        if (quotes.Length == 2)
        {
            return index;
        }

        if (quotes.Length > 2)
        {
            return source.IndexOf(quotes, index, StringComparison.Ordinal) + quotes.Length;
        }

        var verbatim = opening.Value.Contains('@', StringComparison.Ordinal);
        var interpolated = opening.Value.Contains('$', StringComparison.Ordinal);
        var holes = 0;
        while (index < source.Length)
        {
            var current = source[index];
            var next = index + 1 < source.Length ? source[index + 1] : '\0';
            if (holes > 0)
            {
                if (StringStart().Match(source, index) is { Success: true } nested)
                {
                    index = StringEnd(source, nested);
                    continue;
                }

                holes += current == '{' ? 1 : current == '}' ? -1 : 0;
            }
            else if ((!verbatim && current == '\\')
                || (verbatim && current == '"' && next == '"')
                || (interpolated && current == '{' && next == '{'))
            {
                index++;
            }
            else if (interpolated && current == '{')
            {
                holes = 1;
            }
            else if (current == '"')
            {
                return index + 1;
            }

            index++;
        }

        return source.Length;
    }

    // A raw SQL API, up to where its SQL text starts.
    [GeneratedRegex(
        @"\bCommandText\s*\+?=(?!=)"
        + @"|\b(?:ExecuteSqlRaw|ExecuteSqlRawAsync|FromSqlRaw|SqlQueryRaw)\s*(?:<[^()]*>)?\s*\("
        + @"|\bnew\s+(?:Npgsql\.)?Npgsql(?:Batch)?Command\s*\("
        + @"|\bNpgsql(?:Batch)?Command\??\s+\w+\s*=\s*new\s*\("
        + @"|\.CreateCommand\s*\(")]
    private static partial Regex Sink();

    [GeneratedRegex(@"\b(?:FromSql|FromSqlInterpolated|ExecuteSql|ExecuteSqlAsync|ExecuteSqlInterpolated|ExecuteSqlInterpolatedAsync|SqlQuery\s*<[^()]*>)\s*\($")]
    private static partial Regex ParameterizedCall();

    [GeneratedRegex(@"\G(?:\$+@?|@\$*)?(?<quotes>""+)")]
    private static partial Regex StringStart();

    // No "$": an interpolated literal is not a constant text.
    [GeneratedRegex(@"^(?:@?""x*""|""""|""{3,}x*""{3,})$")]
    private static partial Regex Literal();

    [GeneratedRegex(@"^\w+$")]
    private static partial Regex Identifier();

    [GeneratedRegex(@"^[$@]*""+\s*(?:SELECT|INSERT|UPDATE|DELETE|MERGE|CREATE|ALTER|DROP|TRUNCATE|GRANT|REVOKE|WITH|SET|COPY)\b")]
    private static partial Regex SqlStart();

    [GeneratedRegex(@"\s+")]
    private static partial Regex Whitespace();
}
