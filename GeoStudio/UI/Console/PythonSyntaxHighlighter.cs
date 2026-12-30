using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;

namespace GeoStudio.UI.Console
{
    internal static class PythonSyntaxHighlighter
    {
        private static readonly Regex TokenRegex = new(
            @"(?<comment>#[^\r\n]*)" +
            @"|(?<string>""""""[\s\S]*?""""""|'''[\s\S]*?'''|""(?:\\.|[^""\\\r\n])*""|'(?:\\.|[^'\\\r\n])*')" +
            @"|(?<keyword>\b(?:and|as|assert|async|await|break|class|continue|def|del|elif|else|except|False|finally|for|from|global|if|import|in|is|lambda|None|nonlocal|not|or|pass|raise|return|True|try|while|with|yield)\b)" +
            @"|(?<builtin>\b(?:gs|print|len|range|enumerate|zip|int|float|str|bool|list|dict|set|tuple|open|type|isinstance|min|max|sum|abs|round|sorted)\b)" +
            @"|(?<number>\b\d+(?:\.\d+)?\b)",
            RegexOptions.Compiled);

        private static readonly Brush DefaultBrush = new SolidColorBrush(Color.FromRgb(17, 24, 39));
        private static readonly Brush CommentBrush = new SolidColorBrush(Color.FromRgb(21, 128, 61));
        private static readonly Brush StringBrush = new SolidColorBrush(Color.FromRgb(163, 21, 21));
        private static readonly Brush KeywordBrush = new SolidColorBrush(Color.FromRgb(30, 58, 138));
        private static readonly Brush BuiltinBrush = new SolidColorBrush(Color.FromRgb(15, 118, 110));
        private static readonly Brush NumberBrush = new SolidColorBrush(Color.FromRgb(124, 58, 237));

        public static void Apply(TextBlock overlay, string code)
        {
            if (overlay == null) return;
            overlay.Inlines.Clear();
            if (string.IsNullOrEmpty(code)) return;

            int lastIndex = 0;
            foreach (Match m in TokenRegex.Matches(code))
            {
                if (m.Index > lastIndex)
                {
                    overlay.Inlines.Add(new Run(code.Substring(lastIndex, m.Index - lastIndex)) { Foreground = DefaultBrush });
                }

                Brush brush = DefaultBrush;
                FontWeight weight = FontWeights.Normal;

                if (m.Groups["comment"].Success) brush = CommentBrush;
                else if (m.Groups["string"].Success) brush = StringBrush;
                else if (m.Groups["keyword"].Success) { brush = KeywordBrush; weight = FontWeights.Bold; }
                else if (m.Groups["builtin"].Success) { brush = BuiltinBrush; weight = FontWeights.SemiBold; }
                else if (m.Groups["number"].Success) brush = NumberBrush;

                overlay.Inlines.Add(new Run(m.Value) { Foreground = brush, FontWeight = weight });
                lastIndex = m.Index + m.Length;
            }

            if (lastIndex < code.Length)
            {
                overlay.Inlines.Add(new Run(code.Substring(lastIndex)) { Foreground = DefaultBrush });
            }
        }
    }
}
