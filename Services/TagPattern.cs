using Autodesk.Revit.DB;
using SmartTags.Models;
using System;
using System.Collections.Generic;
using System.Linq;

namespace SmartTags.Services
{
    /// <summary>
    /// What the existing tags of one element type have in common. The side of a tag can follow the view ("always on the
    /// right"), the element ("always in front of it"), the way the element stands ("Left type for elements facing left") or a
    /// Yes/No parameter of the element. The pattern tries these rules on the examples themselves, each time leaving out the
    /// example to predict, and keeps the rule that predicts the most of them.
    /// </summary>
    public sealed class TagPattern
    {
        /// <summary>Tags this close on paper stand in the same place.</summary>
        private const double SamePlaceMillimeters = 1.5;
        private const double SameAngle = Math.PI / 36.0; // 5 degrees
        private const double SamePose = Math.PI / 18.0; // 10 degrees
        private const int MaxExamples = 300;
        private const int MaxArrangements = 8;
        private const int MinExamplesPerFlagValue = 3;

        private readonly List<TagExample> _examples;
        private readonly int[] _poses;
        private readonly Dictionary<string, List<TagArrangement>> _arrangements = new Dictionary<string, List<TagArrangement>>();
        private readonly HashSet<string> _contentsWithoutText;
        private Rule _rule;

        private TagPattern(List<TagExample> examples)
        {
            _examples = examples;
            _poses = GroupByPose(examples);
            _contentsWithoutText = new HashSet<string>(
                examples.SelectMany(example => example.Tags).Where(tag => !tag.HasText).Select(tag => tag.Content));
        }

        /// <summary>The number of examples the pattern was learned from.</summary>
        public int ExampleCount => _examples.Count;

        /// <summary>How many of the examples the pattern predicts from the others: same tags in the same place.</summary>
        public int PredictedCount => _rule.Hits;

        /// <summary>The Yes/No parameter that decides between tag places, or null.</summary>
        public string DecidingParameter => _rule.Flag == MirroredFlag ? null : _rule.Flag;

        // Not a possible parameter name: Revit does not allow these characters in one
        private const string MirroredFlag = "{mirrored}";

        public static TagPattern Learn(IList<TagExample> examples)
        {
            if (examples == null || examples.Count == 0)
            {
                throw new ArgumentException("A pattern needs at least one example.", nameof(examples));
            }

            // An even selection keeps every floor represented
            var step = Math.Max(1.0, (double)examples.Count / MaxExamples);
            var used = Enumerable.Range(0, Math.Min(examples.Count, MaxExamples)).Select(i => examples[(int)(i * step)]).ToList();

            var pattern = new TagPattern(used);
            pattern._rule = pattern.FindBestRule();
            return pattern;
        }

        /// <summary>
        /// The ways to tag an element like the examples, the most usual first. All of them show the same content; the
        /// others are for when the first place is taken.
        /// </summary>
        public List<TagArrangement> Suggest(ElementPose pose, IDictionary<string, bool> flags)
        {
            var pool = Enumerable.Range(0, _examples.Count).ToList();
            var flagValue = _rule.Flag == null ? null : GetFlag(_rule.Flag, pose, flags);
            var sameFlag = pool.Where(i => flagValue != null && GetFlag(_rule.Flag, i) == flagValue).ToList();
            if (sameFlag.Count > 0)
            {
                pool = sameFlag;
            }

            var usual = !_rule.ByPose ? pool : InClosestPose(pool, pose.Angle);
            var isNewPose = !usual.Any(i => GetAngleBetween(_examples[i].Pose.Angle, pose.Angle) <= SamePose);
            var result = GetArrangements(usual, _rule.InElementDirections)
                .Select(arrangement => _rule.InElementDirections ? ToView(arrangement, pose, isNewPose) : arrangement)
                .ToList();

            if (usual.Count < pool.Count)
            {
                var content = GetContent(result[0].Tags);
                result.AddRange(GetArrangements(pool, false)
                    .Where(other => GetContent(other.Tags) == content && !result.Any(known => IsSame(known.Tags, other.Tags)))
                    .Select(other => new TagArrangement { Tags = other.Tags, ExampleCount = other.ExampleCount, IsFromOtherPose = true })
                    .ToList());
            }

            return result;
        }

        // ------------------------------------------------------------------ choosing the rule

        private Rule FindBestRule()
        {
            var matches = new[] { GetMatches(false), GetMatches(true) };
            var contents = _examples.Select(example => GetContent(example.Tags)).ToArray();
            var agreement = matches.Select(CountAgreement).ToArray();
            var count = _examples.Count;

            // Ties: the element's directions win, because tags of devices on a wall stand in front of them
            var basic = new[] { true, false }
                .SelectMany(inElement => new[] { false, true }.Select(byPose => new Rule(null, byPose, inElement)))
                .ToList();
            basic.ForEach(Evaluate);
            var overall = Best(basic.Where(rule => !rule.ByPose));
            var perPose = Best(basic.Where(rule => rule.ByPose));

            // A rule for all is worth more than one from few examples per direction, unless it explains too little
            var best = perPose.Hits > overall.Hits || overall.Hits * 2 < count ? perPose : overall;

            var flags = GetVaryingFlags();
            var withFlag = flags
                .SelectMany(flag => basic.Select(rule => new Rule(flag, rule.ByPose, rule.InElementDirections)))
                .Where(rule => IsMoreThanChance(rule, matches[rule.InElementDirections ? 1 : 0], flags.Count * basic.Count))
                .ToList();
            withFlag.ForEach(Evaluate);
            if (withFlag.Count > 0)
            {
                var bestWithFlag = Best(withFlag);
                if (bestWithFlag.Hits >= best.Hits + Math.Max(3, count / 10))
                {
                    best = bestWithFlag;
                }
            }

            return best;

            Rule Best(IEnumerable<Rule> rules)
            {
                // OrderBy is stable, so the first one wins a tie
                return rules
                    .OrderByDescending(rule => rule.Hits)
                    .ThenByDescending(rule => agreement[rule.InElementDirections ? 1 : 0])
                    .First();
            }

            void Evaluate(Rule rule)
            {
                rule.Hits = CountHits(rule, matches[rule.InElementDirections ? 1 : 0], contents);
            }
        }

        /// <summary>
        /// False when the parameter of a rule may fit the tag places by luck, which one of many parameters often does. Compares
        /// how often the most usual place goes with each value of the parameter (likelihood ratio test at 5 %, stricter the
        /// more rules are tried).
        /// </summary>
        private bool IsMoreThanChance(Rule rule, bool[,] matches, int ruleCount)
        {
            var evidence = 0.0;
            var groupCount = 0;
            foreach (var group in Enumerable.Range(0, _examples.Count)
                .Where(i => GetFlag(rule.Flag, i) != null)
                .GroupBy(i => rule.ByPose ? _poses[i] : 0)
                .Select(group => group.ToList()))
            {
                var neighbors = CountNeighbors(group, matches);
                var usual = group.Aggregate((most, next) => neighbors[next] > neighbors[most] ? next : most);
                var byFlag = group.GroupBy(i => GetFlag(rule.Flag, i)).ToList();
                if (byFlag.Count > 1)
                {
                    groupCount++;
                    evidence += byFlag.Sum(members => GetLogLikelihood(members.Count(i => matches[usual, i]), members.Count())) -
                                GetLogLikelihood(group.Count(i => matches[usual, i]), group.Count);
                }
            }

            return groupCount > 0 && evidence >= Math.Log(ruleCount / 0.05) + 1.25 * (groupCount - 1);
        }

        private static double GetLogLikelihood(int hits, int count)
        {
            return new[] { hits, count - hits }.Where(part => part > 0).Sum(part => part * Math.Log((double)part / count));
        }

        /// <summary>How many examples the rule predicts from the other ones.</summary>
        private int CountHits(Rule rule, bool[,] matches, string[] contents)
        {
            var groups = Enumerable.Range(0, _examples.Count)
                .GroupBy(i => (Flag: rule.Flag == null ? null : GetFlag(rule.Flag, i), Pose: rule.ByPose ? _poses[i] : 0))
                .Select(group => (group.Key.Flag, Members: group.ToList()))
                .ToList();

            var hits = 0;
            foreach (var group in groups)
            {
                var neighbors = CountNeighbors(group.Members, matches);
                if (group.Members.Count > 1)
                {
                    hits += group.Members.Count(i => IsPredicted(i, group.Members, neighbors, matches, contents));
                    continue;
                }

                // The only one in its direction: the closest direction decides
                var alone = group.Members[0];
                var others = groups.Where(other => other.Members != group.Members && other.Flag == group.Flag).SelectMany(other => other.Members).ToList();
                if (rule.ByPose && others.Count > 0)
                {
                    var closest = InClosestPose(others, _examples[alone].Pose.Angle);
                    hits += IsPredicted(alone, closest, CountNeighbors(closest, matches), matches, contents) ? 1 : 0;
                }
            }

            return hits;
        }

        private static Dictionary<int, int> CountNeighbors(List<int> members, bool[,] matches)
        {
            return members.ToDictionary(i => i, i => members.Count(j => matches[i, j]));
        }

        private static bool IsPredicted(int example, List<int> members, Dictionary<int, int> neighbors, bool[,] matches, string[] contents)
        {
            var others = members.Where(i => i != example).ToList();
            var isMember = others.Count < members.Count;
            var content = GetMostCommon(others.Select(i => contents[i]));
            var predicted = -1;
            var predictedNeighbors = -1;
            foreach (var i in others.Where(i => contents[i] == content))
            {
                var count = neighbors[i] - (isMember && matches[i, example] ? 1 : 0);
                if (count > predictedNeighbors)
                {
                    predicted = i;
                    predictedNeighbors = count;
                }
            }

            return matches[predicted, example];
        }

        private bool[,] GetMatches(bool inElementDirections)
        {
            var tags = _examples.Select(example => GetTags(example, inElementDirections)).ToList();
            var matches = new bool[tags.Count, tags.Count];
            for (int i = 0; i < tags.Count; i++)
            {
                for (int j = i; j < tags.Count; j++)
                {
                    matches[i, j] = matches[j, i] = IsSame(tags[i], tags[j]);
                }
            }

            return matches;
        }

        private static int CountAgreement(bool[,] matches)
        {
            return matches.Cast<bool>().Count(match => match);
        }

        /// <summary>Yes/No parameters that differ between the examples, with enough examples for both values.</summary>
        private List<string> GetVaryingFlags()
        {
            return _examples
                .SelectMany(example => example.Flags.Keys)
                .Concat(new[] { MirroredFlag })
                .Distinct()
                .Where(flag => new bool?[] { true, false }.All(value =>
                    Enumerable.Range(0, _examples.Count).Count(i => GetFlag(flag, i) == value) >= MinExamplesPerFlagValue))
                .OrderBy(flag => flag, StringComparer.Ordinal)
                .ToList();
        }

        private bool? GetFlag(string flag, int example)
        {
            return GetFlag(flag, _examples[example].Pose, _examples[example].Flags);
        }

        private static bool? GetFlag(string flag, ElementPose pose, IDictionary<string, bool> flags)
        {
            if (flag == MirroredFlag)
            {
                return pose.IsMirrored;
            }

            return flags != null && flags.TryGetValue(flag, out var value) ? value : (bool?)null;
        }

        // ------------------------------------------------------------------ directions the elements stand in

        private static int[] GroupByPose(List<TagExample> examples)
        {
            var centers = new List<double>();
            return examples.Select(example =>
            {
                var index = centers.FindIndex(center => GetAngleBetween(center, example.Pose.Angle) <= SamePose);
                if (index < 0)
                {
                    centers.Add(example.Pose.Angle);
                    index = centers.Count - 1;
                }

                return index;
            }).ToArray();
        }

        private List<int> InClosestPose(List<int> members, double angle)
        {
            var closest = members.OrderBy(i => GetAngleBetween(_examples[i].Pose.Angle, angle)).First();
            return members.Where(i => _poses[i] == _poses[closest]).ToList();
        }

        private static double GetAngleBetween(double a, double b)
        {
            var difference = Math.Abs(a - b) % (2.0 * Math.PI);
            return Math.Min(difference, 2.0 * Math.PI - difference);
        }

        // ------------------------------------------------------------------ usual places

        /// <summary>The arrangements among these examples, the most usual first.</summary>
        private List<TagArrangement> GetArrangements(List<int> members, bool inElementDirections)
        {
            var key = inElementDirections + ":" + string.Join(",", members);
            if (!_arrangements.TryGetValue(key, out var arrangements))
            {
                arrangements = FindArrangements(members, inElementDirections);
                _arrangements[key] = arrangements;
            }

            return arrangements;
        }

        private List<TagArrangement> FindArrangements(List<int> members, bool inElementDirections)
        {
            var content = GetMostCommon(members.Select(i => GetContent(_examples[i].Tags)));
            var remaining = members
                .Where(i => GetContent(_examples[i].Tags) == content)
                .Select(i => GetTags(_examples[i], inElementDirections))
                .ToList();
            var total = remaining.Count;

            var arrangements = new List<TagArrangement>();
            while (remaining.Count > 0 && arrangements.Count < MaxArrangements)
            {
                var alike = remaining
                    .Select(tags => remaining.Where(other => IsSame(tags, other)).ToList())
                    .Aggregate((most, next) => next.Count > most.Count ? next : most);

                // Rare places are mostly the ones that were squeezed in somewhere
                if (arrangements.Count > 0 && alike.Count * 20 < total)
                {
                    break;
                }

                arrangements.Add(new TagArrangement { Tags = GetTypical(alike), ExampleCount = alike.Count });
                remaining = remaining.Except(alike).ToList();
            }

            return arrangements;
        }

        private List<LearnedTag> GetTypical(List<List<LearnedTag>> alike)
        {
            var middle = Enumerable.Range(0, alike[0].Count)
                .Select(tag => new PaperPoint(
                    GetMedian(alike.Select(tags => tags[tag].Head.X)),
                    GetMedian(alike.Select(tags => tags[tag].Head.Y))))
                .ToList();

            // A real example, so that its leader fits its tag
            var typical = alike.OrderBy(tags => middle.Select((point, tag) => point.DistanceTo(tags[tag].Head)).Sum()).First();
            return typical.Select(tag => Copy(tag, tag.Head, tag.Angle, tag.LeaderElbow, tag.LeaderEnd, !_contentsWithoutText.Contains(tag.Content))).ToList();
        }

        private static double GetMedian(IEnumerable<double> values)
        {
            var sorted = values.OrderBy(value => value).ToList();
            return (sorted[(sorted.Count - 1) / 2] + sorted[sorted.Count / 2]) / 2.0;
        }

        private static string GetMostCommon(IEnumerable<string> contents)
        {
            return contents.GroupBy(content => content).OrderByDescending(group => group.Count()).First().Key;
        }

        // ------------------------------------------------------------------ comparing tags

        private static string GetContent(IEnumerable<LearnedTag> tags)
        {
            return string.Join("\n", tags.Select(tag => tag.Content).OrderBy(content => content, StringComparer.Ordinal));
        }

        /// <summary>The tags of an example in a fixed order, seen from the view or from the element.</summary>
        private static List<LearnedTag> GetTags(TagExample example, bool inElementDirections)
        {
            var tags = inElementDirections
                ? example.Tags.Select(tag => Copy(
                    tag,
                    example.Pose.ToElement(tag.Head),
                    example.Pose.ToElement(tag.Angle),
                    Convert(tag.LeaderElbow, example.Pose.ToElement),
                    Convert(tag.LeaderEnd, example.Pose.ToElement),
                    tag.HasText))
                : example.Tags;

            return tags
                .OrderBy(tag => tag.Content, StringComparer.Ordinal)
                .ThenBy(tag => Math.Round(tag.Head.X, 3))
                .ThenBy(tag => tag.Head.Y)
                .ToList();
        }

        private static bool IsSame(List<LearnedTag> first, List<LearnedTag> second)
        {
            return first.Count == second.Count && !first.Where((tag, i) => !IsSame(tag, second[i])).Any();
        }

        private static bool IsSame(LearnedTag first, LearnedTag second)
        {
            return first.TagTypeId == second.TagTypeId &&
                   first.Orientation == second.Orientation &&
                   first.HasLeader == second.HasLeader &&
                   first.Head.DistanceTo(second.Head) <= SamePlaceMillimeters / 304.8 &&
                   (first.Orientation != TagOrientation.AnyModelDirection || GetAngleBetween(first.Angle, second.Angle) <= SameAngle);
        }

        /// <param name="isNewPose">
        /// True when no example stands like this element. A "Right" type that ends up on the left then becomes the "Left" one;
        /// with examples it is known which type belongs there.
        /// </param>
        private static TagArrangement ToView(TagArrangement arrangement, ElementPose pose, bool isNewPose)
        {
            var tags = arrangement.Tags.Select(tag => Copy(
                tag,
                pose.ToView(tag.Head),
                pose.ToView(tag.Angle),
                Convert(tag.LeaderElbow, pose.ToView),
                Convert(tag.LeaderEnd, pose.ToView),
                tag.HasText)).ToList();
            foreach (var tag in tags.Where(tag => isNewPose && tag.OppositeTypeId != null && IsOpposite(tag.SourceHead.Value, tag.Head)))
            {
                tag.TagTypeId = tag.OppositeTypeId;
            }

            return new TagArrangement { ExampleCount = arrangement.ExampleCount, Tags = tags };
        }

        private static bool IsOpposite(PaperPoint first, PaperPoint second)
        {
            var origin = new PaperPoint(0, 0);
            var lengths = origin.DistanceTo(first) * origin.DistanceTo(second);
            return lengths > 0 && (first.X * second.X + first.Y * second.Y) / lengths < -Math.Cos(SamePose);
        }

        private static PaperPoint? Convert(PaperPoint? point, Func<PaperPoint, PaperPoint> convert)
        {
            return point == null ? (PaperPoint?)null : convert(point.Value);
        }

        private static LearnedTag Copy(LearnedTag tag, PaperPoint head, double angle, PaperPoint? elbow, PaperPoint? end, bool hasText)
        {
            return new LearnedTag
            {
                TagTypeId = tag.TagTypeId,
                OppositeTypeId = tag.OppositeTypeId,
                Content = tag.Content,
                Head = head,
                SourceHead = tag.SourceHead ?? tag.Head,
                Orientation = tag.Orientation,
                Angle = angle,
                HasLeader = tag.HasLeader,
                LeaderEndCondition = tag.LeaderEndCondition,
                LeaderElbow = elbow,
                LeaderEnd = end,
                HasText = hasText
            };
        }

        private sealed class Rule
        {
            public Rule(string flag, bool byPose, bool inElementDirections)
            {
                Flag = flag;
                ByPose = byPose;
                InElementDirections = inElementDirections;
            }

            /// <summary>The Yes/No parameter that decides, or null.</summary>
            public string Flag { get; }

            /// <summary>Elements only follow examples that stand in the same direction.</summary>
            public bool ByPose { get; }

            /// <summary>Tags keep their place seen from the element instead of seen from the view.</summary>
            public bool InElementDirections { get; }

            public int Hits { get; set; }
        }
    }
}
