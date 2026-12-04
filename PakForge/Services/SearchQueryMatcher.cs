using System;
using System.Collections.Generic;
using System.Text;
using System.Text.RegularExpressions;

namespace PakForge.Services;

/// <summary>
/// Parses and evaluates asset search queries supporting either regular expressions
/// or space-separated multi-term AND matching with '-' exclusion tokens (e.g. "tunable k36 -test").
/// </summary>
public sealed class SearchQueryMatcher
{
    private readonly Regex? _regex;
    private readonly string[] _includeTerms;
    private readonly string[] _excludeTerms;

    private SearchQueryMatcher(Regex? regex, string[] includeTerms, string[] excludeTerms)
    {
        _regex = regex;
        _includeTerms = includeTerms;
        _excludeTerms = excludeTerms;
    }

    public static SearchQueryMatcher? TryParse(string? rawQuery, bool useRegex, out string? error)
    {
        error = null;
        var query = rawQuery?.Trim() ?? string.Empty;
        if (string.IsNullOrEmpty(query))
            return null;

        if (useRegex)
        {
            try
            {
                var regex = new Regex(query, RegexOptions.IgnoreCase | RegexOptions.Compiled);
                return new SearchQueryMatcher(regex, [], []);
            }
            catch (ArgumentException ex)
            {
                error = ex.Message;
                return null;
            }
        }

        var includes = new List<string>();
        var excludes = new List<string>();

        foreach (var token in Tokenize(query))
        {
            if (token.Length > 1 && token[0] == '-')
            {
                var term = token[1..];
                if (!string.IsNullOrEmpty(term))
                    excludes.Add(term);
            }
            else if (token != "-")
            {
                includes.Add(token);
            }
        }

        if (includes.Count == 0 && excludes.Count == 0)
            return null;

        return new SearchQueryMatcher(null, includes.ToArray(), excludes.ToArray());
    }

    public bool IsMatch(string path)
    {
        if (_regex != null)
            return _regex.IsMatch(path);

        for (int i = 0; i < _includeTerms.Length; i++)
        {
            if (!path.Contains(_includeTerms[i], StringComparison.OrdinalIgnoreCase))
                return false;
        }

        for (int i = 0; i < _excludeTerms.Length; i++)
        {
            if (path.Contains(_excludeTerms[i], StringComparison.OrdinalIgnoreCase))
                return false;
        }

        return true;
    }

    private static List<string> Tokenize(string input)
    {
        var tokens = new List<string>();
        var current = new StringBuilder();
        bool inQuotes = false;

        for (int i = 0; i < input.Length; i++)
        {
            char c = input[i];
            if (c == '"')
            {
                inQuotes = !inQuotes;
                continue;
            }

            if (char.IsWhiteSpace(c) && !inQuotes)
            {
                if (current.Length > 0)
                {
                    tokens.Add(current.ToString());
                    current.Clear();
                }
                continue;
            }

            current.Append(c);
        }

        if (current.Length > 0)
            tokens.Add(current.ToString());

        return tokens;
    }
}
