using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace DeskPins.Core
{
    /// <summary>
    /// 便签链接协议策略：内置 http / https / mailto / file 始终允许，其余协议由用户在设置中显式加入白名单。
    /// 这里只做纯字符串 / Uri 规则，不访问注册表或启动进程。
    /// </summary>
    public static class LinkPolicy
    {
        public static readonly string[] BuiltInSchemes = { "http", "https", "mailto", "file" };
        private static readonly Regex SchemePattern = new Regex(@"^[A-Za-z][A-Za-z0-9+.\-]*$", RegexOptions.Compiled);
        private static readonly Regex AutoLinkPattern = new Regex(@"(?<![A-Za-z0-9+.\-])(?:[A-Za-z][A-Za-z0-9+.\-]*://|mailto:)[^\s<>]+", RegexOptions.Compiled | RegexOptions.IgnoreCase);
        private static readonly char[] Separators = { ';', ',', ' ', '\t', '\r', '\n', '，', '；', '、' };

        /// <summary>去掉首尾空白与遗留的 :// 或 : 后缀，并统一为小写。</summary>
        public static string NormalizeScheme(string raw)
        {
            if (raw == null) return "";
            string scheme = raw.Trim();
            if (scheme.EndsWith("://", StringComparison.Ordinal)) scheme = scheme.Substring(0, scheme.Length - 3);
            else if (scheme.EndsWith(":", StringComparison.Ordinal)) scheme = scheme.Substring(0, scheme.Length - 1);
            return scheme.Trim().ToLowerInvariant();
        }

        public static bool IsValidScheme(string scheme)
        {
            return !string.IsNullOrWhiteSpace(scheme) && SchemePattern.IsMatch(scheme.Trim());
        }

        public static List<string> ParseSchemes(string raw)
        {
            var result = new List<string>();
            if (string.IsNullOrWhiteSpace(raw)) return result;
            foreach (var token in raw.Split(Separators, StringSplitOptions.RemoveEmptyEntries))
            {
                string scheme = NormalizeScheme(token);
                if (IsValidScheme(scheme) && !result.Contains(scheme)) result.Add(scheme);
            }
            return result;
        }

        public static string FindInvalidScheme(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return null;
            foreach (var token in raw.Split(Separators, StringSplitOptions.RemoveEmptyEntries))
            {
                string scheme = NormalizeScheme(token);
                if (!IsValidScheme(scheme)) return token.Trim();
            }
            return null;
        }

        public static List<string> NormalizeSchemes(IEnumerable<string> schemes)
        {
            var result = new List<string>();
            if (schemes == null) return result;
            foreach (var item in schemes)
            {
                string scheme = NormalizeScheme(item);
                if (IsValidScheme(scheme) && !result.Contains(scheme)) result.Add(scheme);
            }
            return result;
        }

        public static string FormatSchemes(IEnumerable<string> schemes)
        {
            return string.Join("; ", NormalizeSchemes(schemes));
        }

        public static bool IsAllowed(Uri uri, IEnumerable<string> customSchemes)
        {
            return uri != null && IsAllowedScheme(uri.Scheme, customSchemes);
        }

        public static bool IsAllowedScheme(string scheme, IEnumerable<string> customSchemes)
        {
            if (string.IsNullOrWhiteSpace(scheme)) return false;
            string normalized = scheme.Trim().ToLowerInvariant();
            if (BuiltInSchemes.Contains(normalized)) return true;
            if (customSchemes == null) return false;
            foreach (var item in customSchemes)
            {
                if (NormalizeScheme(item) == normalized) return true;
            }
            return false;
        }

        /// <summary>从纯文本 Run 中取出覆盖 characterIndex 的链接文本；没有时返回 null。</summary>
        public static string FindAutoLink(string text, int characterIndex)
        {
            if (string.IsNullOrEmpty(text)) return null;
            var matches = AutoLinkPattern.Matches(text);
            if (characterIndex >= 0)
            {
                foreach (Match match in matches)
                {
                    if (characterIndex >= match.Index && characterIndex < match.Index + match.Length) return match.Value;
                }
            }
            int previous = characterIndex - 1;
            if (previous >= 0)
            {
                foreach (Match match in matches)
                {
                    if (previous >= match.Index && previous < match.Index + match.Length) return match.Value;
                }
            }
            return null;
        }
    }
}
