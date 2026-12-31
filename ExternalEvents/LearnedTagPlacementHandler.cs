using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using SmartTags.Services;
using SmartTags.Models;
using System;
using System.Collections.Generic;
using System.Linq;

namespace SmartTags.ExternalEvents
{
    /// <summary>Tags elements the way similar elements are tagged already, for Tag all, Tag selected and Select.</summary>
    public class LearnedTagPlacementHandler : IExternalEventHandler
    {
        private readonly LearnedTagCache _learned;

        public LearnedTagPlacementHandler(LearnedTagCache learned)
        {
            _learned = learned;
        }

        /// <summary>The elements to tag (see <see cref="TagTarget.Key"/>), or null for all elements of the chosen types.</summary>
        public IList<(ElementId LinkId, ElementId ElementId)> TargetKeys { get; set; }

        /// <summary>The element types to tag when no elements are given (see <see cref="LearnedTypeInfo.TypeKey"/>).</summary>
        public ISet<string> TypeKeys { get; set; }
        public bool SkipIfAlreadyTagged { get; set; }
        public double GapMillimeters { get; set; }

        /// <summary>
        /// True while the user clicks elements one by one: only problems are reported, and the new tags are not learned from
        /// between two clicks.
        /// </summary>
        public bool IsOneByOne { get; set; }

        /// <summary>Receives the result; the flag is set when something needs attention.</summary>
        public Action<string, bool> OnStatusMessage { get; set; }

        /// <summary>Called when tags were added.</summary>
        public Action OnTagged { get; set; }

        public void Execute(UIApplication app)
        {
            try
            {
                var doc = app.ActiveUIDocument?.Document;
                var view = doc?.ActiveView;
                if (view != null)
                {
                    PlaceTags(doc, view);
                }
            }
            catch (Exception ex)
            {
                OnStatusMessage?.Invoke($"Error: {ex.Message}", true);
            }
        }

        private void PlaceTags(Document doc, View view)
        {
            var counts = new Counts();
            var planned = Plan(doc, view, counts);
            if (planned.Count > 0)
            {
                LoadTagFrames(doc, view, planned);
                if (!Place(doc, view, planned, counts))
                {
                    OnStatusMessage?.Invoke("Revit did not accept the tags. Nothing was changed.", true);
                    return;
                }
            }

            if (!IsOneByOne || counts.NeedsAttention)
            {
                OnStatusMessage?.Invoke(counts.BuildMessage(), counts.NeedsAttention);
            }

            if (counts.Tagged > 0 && !IsOneByOne)
            {
                OnTagged?.Invoke();
            }
        }

        /// <summary>The elements to tag, each with the ways that similar elements are tagged.</summary>
        private List<(TagTarget Target, List<TagArrangement> Arrangements)> Plan(Document doc, View view, Counts counts)
        {
            var model = _learned.Get(doc, view, IsOneByOne);
            var targets = TargetKeys != null
                ? TargetKeys.Select(key => TagTarget.FromKey(doc, key)).Where(target => target?.Element.Category != null)
                : model.CollectTargets(doc, view).Where(target => TypeKeys.Contains(TagExampleCollector.GetTypeKey(target.Element)));

            // Any tag counts: an element with an address and a height tag gets both or none
            var alreadyTagged = SkipIfAlreadyTagged
                ? TagExistenceChecker.GetTaggedKeysInView(doc, view, ElementId.InvalidElementId)
                : null;

            var planned = new List<(TagTarget, List<TagArrangement>)>();
            foreach (var target in targets.ToList())
            {
                if (alreadyTagged != null && alreadyTagged.Contains(target.Key))
                {
                    counts.Skipped++;
                    continue;
                }

                var pattern = model.GetPattern(TagExampleCollector.GetTypeKey(target.Element));
                if (pattern == null)
                {
                    counts.WithoutExample++;
                    continue;
                }

                planned.Add((target, LearnedTagService.Suggest(pattern, target, view)));
            }

            return planned;
        }

        // Before the transaction, because Revit does not open tag families within one
        private static void LoadTagFrames(Document doc, View view, List<(TagTarget Target, List<TagArrangement> Arrangements)> planned)
        {
            var tagTypeIds = planned
                .SelectMany(element => element.Arrangements)
                .SelectMany(arrangement => arrangement.Tags)
                .Select(tag => tag.TagTypeId)
                .Distinct();
            foreach (var tagTypeId in tagTypeIds)
            {
                TagFrameService.Load(doc, view, tagTypeId, true);
            }
        }

        private bool Place(Document doc, View view, List<(TagTarget Target, List<TagArrangement> Arrangements)> planned, Counts counts)
        {
            using (var transaction = new Transaction(doc, "SmartTags: Tag Like Existing"))
            {
                transaction.Start();

                var detector = new TagCollisionDetector(view, GapMillimeters);
                detector.CollectObstacles(doc);

                var service = new LearnedTagService(doc, view, detector);
                foreach (var element in planned)
                {
                    counts.Add(service.Place(element.Target, element.Arrangements));
                }

                if (counts.Tagged == 0)
                {
                    transaction.RollBack();
                    return true;
                }

                return transaction.Commit() == TransactionStatus.Committed;
            }
        }

        public string GetName()
        {
            return "SmartTags Learned Tag Placement";
        }

        private sealed class Counts
        {
            private int _collisions;
            private int _withoutValue;
            private int _wrongType;
            private int _failed;
            private string _firstError;

            public int Tagged { get; private set; }
            public int Skipped { get; set; }
            public int WithoutExample { get; set; }

            public bool NeedsAttention =>
                _collisions + _withoutValue + _wrongType + _failed + WithoutExample > 0 || Tagged == 0;

            public void Add(LearnedTagResult result)
            {
                Tagged += result.TagCount > 0 ? 1 : 0;
                _collisions += result.TagCount > 0 && !result.CollisionFree ? 1 : 0;
                _wrongType += result.TypesApplied ? 0 : 1;
                _withoutValue += result.HasNoValue ? 1 : 0;
                if (result.Error != null)
                {
                    _failed++;
                    _firstError = _firstError ?? result.Error;
                }
            }

            public string BuildMessage()
            {
                if (Tagged + _failed + _withoutValue + WithoutExample == 0)
                {
                    return Skipped > 0
                        ? $"All {Skipped} element(s) are already tagged in this view."
                        : "No elements to tag were found in the active view.";
                }

                // What needs attention comes first: the line is cut off at the end when it does not fit
                var parts = new List<string> { $"Tagged {Tagged} element(s)." };
                AddPart(parts, _failed, $"{_failed} could not be tagged: {_firstError}");
                AddPart(parts, WithoutExample, $"{WithoutExample} have no example yet: tag one like them by hand first.");
                AddPart(parts, _withoutValue, $"{_withoutValue} have no value for their tag.");
                AddPart(parts, _wrongType, $"{_wrongType} kept Revit's default tag type.");
                AddPart(parts, _collisions, $"{_collisions} could not avoid collisions.");
                AddPart(parts, Skipped, $"Skipped {Skipped} already tagged.");
                return string.Join(" ", parts);
            }

            private static void AddPart(List<string> parts, int count, string text)
            {
                if (count > 0)
                {
                    parts.Add(text);
                }
            }
        }
    }
}
