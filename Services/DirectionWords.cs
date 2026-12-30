using SmartTags.ExternalEvents;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace SmartTags.Services
{
    /// <summary>
    /// Finds the placement direction in a tag type name, in English and Estonian. Only whole words count, so the
    /// "up" in "Group" is not a direction; "TagLeft" and "Tag_left" are two words.
    /// </summary>
    public static class DirectionWords
    {
        private static readonly Dictionary<PlacementDirection, string[]> Words = new Dictionary<PlacementDirection, string[]>
        {
            { PlacementDirection.Left, new[] { "left", "vasak", "vasakul", "vasakule", "vasakpoolne" } },
            { PlacementDirection.Right, new[] { "right", "parem", "paremal", "paremale", "parempoolne" } },
            { PlacementDirection.Up, new[] { "up", "üles", "üleval", "ülal", "ülemine", "ules", "uleval", "ulal", "ulemine" } },
            { PlacementDirection.Down, new[] { "down", "alla", "alumine" } }
        };

        // Estonian for "below", but also an English word: "All info" is not a direction, "Silt all" is.
        private const string LastWordOnlyDown = "all";

        /// <summary>
        /// True when the name contains a word for the direction, or the keyword written together with one
        /// (keyword "arrow" finds "arrowleft").
        /// </summary>
        public static bool Contains(string name, PlacementDirection direction, string keyword = null)
        {
            var tokens = Split(name);
            if (tokens.Any(token => Words[direction].Contains(token)))
            {
                return true;
            }

            if (direction == PlacementDirection.Down && tokens.LastOrDefault() == LastWordOnlyDown)
            {
                return true;
            }

            var lowerKeyword = Normalize(keyword);
            return lowerKeyword.Length > 0 &&
                   Words[direction].Any(word => ContainsWholeEnd(Normalize(name), lowerKeyword + word));
        }

        /// <summary>
        /// The name without its direction words. Types that differ only in direction ("Lock, Left" and "Lock, Right")
        /// give the same result.
        /// </summary>
        public static string WithoutDirection(string name)
        {
            var tokens = Split(name);
            if (tokens.LastOrDefault() == LastWordOnlyDown)
            {
                tokens.RemoveAt(tokens.Count - 1);
            }

            return string.Join(" ", tokens.Where(token => !Words.Values.Any(words => words.Contains(token))));
        }

        private static string Normalize(string text)
        {
            return (text ?? string.Empty).Trim().Normalize(NormalizationForm.FormC).ToLowerInvariant();
        }

        // The pattern must not run on into a longer word ("tagup" is not in "tagupper")
        private static bool ContainsWholeEnd(string text, string pattern)
        {
            for (var index = text.IndexOf(pattern, StringComparison.Ordinal); index >= 0; index = text.IndexOf(pattern, index + 1, StringComparison.Ordinal))
            {
                var end = index + pattern.Length;
                if (end == text.Length || !char.IsLetter(text[end]))
                {
                    return true;
                }
            }

            return false;
        }

        // Words are runs of letters; a capital after a small letter starts a new one. Numbers are kept as words of
        // their own so that "2.5 Left" and "3.5 Right" do not count as the same type.
        private static List<string> Split(string name)
        {
            var tokens = new List<string>();
            var current = new StringBuilder();
            var text = (name ?? string.Empty).Normalize(NormalizationForm.FormC);

            for (int i = 0; i < text.Length; i++)
            {
                var c = text[i];
                var startsWord = current.Length > 0 &&
                    (char.IsLetter(c) != char.IsLetter(text[i - 1]) || (char.IsUpper(c) && char.IsLower(text[i - 1])));

                if (startsWord || !char.IsLetterOrDigit(c))
                {
                    Flush(tokens, current);
                }

                if (char.IsLetterOrDigit(c))
                {
                    current.Append(c);
                }
            }

            Flush(tokens, current);
            return tokens;
        }

        private static void Flush(List<string> tokens, StringBuilder current)
        {
            if (current.Length > 0)
            {
                tokens.Add(current.ToString().ToLowerInvariant());
                current.Clear();
            }
        }
    }
}
