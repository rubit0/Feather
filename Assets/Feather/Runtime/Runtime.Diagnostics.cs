using System;
using System.Globalization;
using System.Text.RegularExpressions;
using Esprima;
using Jint.Runtime;

namespace Feather
{
    public partial class Runtime
    {
#if UNITY_EDITOR
        private static readonly Regex AssetFramePattern = new Regex(
            @"(?<path>(?:Assets|Packages)/[^\r\n]*?):(?<line>\d+):(?<column>\d+)(?=\)?[ \t]*\r?$)",
            RegexOptions.Multiline | RegexOptions.CultureInvariant);
#endif

        public static string FormatJsException(Exception exception, JavaScript asset) =>
            FormatException(exception, asset == null ? "script" : FormatAssetPath(asset), false);

        internal static string FormatJsDiagnostic(Exception exception, JavaScript asset = null) =>
            FormatException(exception, asset == null ? "script" : FormatAssetPath(asset), true);

        internal static string FormatReplException(Exception exception) => FormatException(exception, "Feather REPL", false);

        private static string FormatException(Exception exception, string fallbackPath, bool links)
        {
            if (exception == null)
                return "Unknown error";

            if (exception is JavaScriptException jsException)
            {
                var location = jsException.Location;
                var path = string.IsNullOrEmpty(location.Source) ? fallbackPath : location.Source;
                var line = location.Start.Line;
                var column = line > 0 ? location.Start.Column + 1 : 0;
                var header = $"{FormatSourceLocation(path, line, column, links)} {exception.Message}";
                var stack = jsException.JavaScriptStackTrace;
                if (string.IsNullOrWhiteSpace(stack))
                    return header;

#if UNITY_EDITOR
                if (links)
                    stack = AssetFramePattern.Replace(stack, match => FormatSourceLocation(
                        match.Groups["path"].Value,
                        int.Parse(match.Groups["line"].Value, CultureInfo.InvariantCulture),
                        int.Parse(match.Groups["column"].Value, CultureInfo.InvariantCulture),
                        true));
#endif
                return header + "\n" + stack;
            }

            if (exception is ParserException parserException && parserException.LineNumber > 0)
            {
                return $"{FormatSourceLocation(fallbackPath, parserException.LineNumber, parserException.Column, links)} " +
                    exception.Message;
            }

            return exception.InnerException != null
                ? FormatException(exception.InnerException, fallbackPath, links)
                : $"{fallbackPath}: {exception.Message}";
        }

        private static string FormatSourceLocation(string path, int line, int column, bool links)
        {
            if (line <= 0)
                return path + ":";

            var location = $"{path}:{line}:{column}";
#if UNITY_EDITOR
            if (links && (path.StartsWith("Assets/", StringComparison.Ordinal) ||
                          path.StartsWith("Packages/", StringComparison.Ordinal)))
            {
                var target = Uri.EscapeDataString(path);
                var label = System.Net.WebUtility.HtmlEncode(location);
                // The Unity 6 Console renders IMGUI text with TextCore link tags.
                var color = UnityEditor.EditorGUIUtility.isProSkin ? "#40a0ff" : "#0054a8";
                return $"<color={color}><link=\"featherFile='{target}' featherLine='{line}' featherColumn='{column}'\">{label}</link></color>";
            }
#endif
            return location;
        }
    }
}
