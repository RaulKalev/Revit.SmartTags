using Autodesk.Revit.DB;
using SmartTags.Models;
using System;
using System.Collections.Generic;
using System.Linq;

namespace SmartTags.Services
{
    /// <summary>
    /// Tags elements the way similar elements are tagged already (see <see cref="TagPattern"/>), through the same placement
    /// steps as all other tags (<see cref="TagLayoutService"/>). Needs an open transaction.
    /// </summary>
    public class LearnedTagService
    {
        /// <summary>Room between an element and its tag on paper where no learned place is free.</summary>
        private const double ClearanceOnPaperMillimeters = 0.6;

        private readonly Document _doc;
        private readonly View _view;
        private readonly TagCollisionDetector _detector;

        public LearnedTagService(Document doc, View view, TagCollisionDetector detector)
        {
            _doc = doc;
            _view = view;
            _detector = detector;
        }

        public static List<TagArrangement> Suggest(TagPattern pattern, TagTarget target, View view)
        {
            return pattern.Suggest(ElementPoseReader.GetPose(target, view), ElementPoseReader.GetFlags(target.Element));
        }

        /// <summary>
        /// Gives an element all its tags, at the first learned place that is free. When none is, the tags of the most usual
        /// place move together to the closest free position.
        /// </summary>
        public LearnedTagResult Place(TagTarget target, List<TagArrangement> arrangements)
        {
            if (!ElementPoseReader.TryGetPosition(target, _view, out var anchor))
            {
                return new LearnedTagResult { Error = "The element has no position in this view." };
            }

            var measurements = new Dictionary<string, TagMeasurement>();
            List<PlannedTag> usual = null;
            foreach (var arrangement in arrangements)
            {
                var planned = Plan(target, anchor, arrangement, measurements, out var error);
                if (planned == null)
                {
                    return new LearnedTagResult { Error = error };
                }

                if (planned.Count == 0)
                {
                    return new LearnedTagResult { HasNoValue = true };
                }

                usual = usual ?? planned;
                if (planned.All(tag => IsFree(tag, target, !arrangement.IsFromOtherPose)))
                {
                    return Create(target, planned, true);
                }
            }

            var isFree = MoveToFreePlace(usual, target, anchor);
            return Create(target, usual, isFree);
        }

        /// <summary>
        /// The layouts for an arrangement, without the tags that would stay empty although the examples always show a text.
        /// Null, with an error, when Revit refuses a tag.
        /// </summary>
        private List<PlannedTag> Plan(
            TagTarget target, XYZ anchor, TagArrangement arrangement, Dictionary<string, TagMeasurement> measurements, out string error)
        {
            error = null;
            var planned = new List<PlannedTag>();
            foreach (var tag in arrangement.Tags)
            {
                var layout = ToLayout(tag, anchor);
                var settings = ToSettings(tag);

                // The size only depends on the type and the direction of the text, so other places need no new measuring
                var key = $"{tag.TagTypeId}|{tag.Orientation}|{Math.Round(layout.RotationAngle, 3)}";
                if (!measurements.TryGetValue(key, out var measurement))
                {
                    measurement = TagLayoutService.MeasureNew(_doc, _view, target, layout, settings, _detector, out error);
                    if (measurement == null)
                    {
                        return null;
                    }

                    measurements[key] = measurement;
                }

                if (measurement.HasText || !tag.HasText)
                {
                    layout.TagBox = measurement.Box;
                    planned.Add(new PlannedTag { Layout = layout, Settings = settings });
                }
            }

            return planned;
        }

        private bool IsFree(PlannedTag tag, TagTarget target, bool mayTouchHost)
        {
            return tag.Layout.TagBox == null ||
                   _detector.IsFree(tag.Layout.Anchor, tag.Layout.Head, tag.Layout.TagBox, target, mayTouchHost);
        }

        private bool MoveToFreePlace(List<PlannedTag> tags, TagTarget target, XYZ anchor)
        {
            var measured = tags.Where(tag => tag.Layout.TagBox != null).ToList();
            if (measured.Count == 0)
            {
                return true;
            }

            // One box around all tags of the element, relative to the head of the first one
            var head = measured[0].Layout.Head;
            var box = measured.Select(tag => Offset(tag.Layout.TagBox, tag.Layout.Head - head)).Aggregate(
                (all, next) => all.Include(next.MinX, next.MinY).Include(next.MaxX, next.MaxY));
            var clearance = ClearanceOnPaperMillimeters / 304.8 * Math.Max(1, _view.Scale);
            var minimumDistance = measured.Any(tag => tag.Settings.HasLeader) ? (head - anchor).GetLength() : 0.0;

            var shift = _detector.FindValidPosition(anchor, head, box, target, clearance, minimumDistance, out var isFree) - head;
            foreach (var layout in tags.Select(tag => tag.Layout))
            {
                layout.Head = layout.Head + shift;
                if (shift.GetLength() > 1e-6)
                {
                    // The learned bend belongs to the learned place
                    layout.LeaderElbow = null;
                }
            }

            return isFree;
        }

        private TagCollisionDetector.ObstacleBounds Offset(TagCollisionDetector.ObstacleBounds box, XYZ offset)
        {
            return box.Offset(offset.DotProduct(_view.RightDirection), offset.DotProduct(_view.UpDirection));
        }

        private LearnedTagResult Create(TagTarget target, List<PlannedTag> planned, bool isFree)
        {
            var result = new LearnedTagResult { CollisionFree = isFree };
            foreach (var tag in planned)
            {
                var placed = TagLayoutService.PlaceNew(_doc, _view, target, tag.Settings, () => tag.Layout, _detector, out var error);
                if (placed == null)
                {
                    result.Error = result.Error ?? error;
                    continue;
                }

                result.TagCount++;
                result.TypesApplied &= placed.TypeApplied;
                _detector.AddNewTag(placed.Bounds);
            }

            return result;
        }

        private TagLayout ToLayout(LearnedTag tag, XYZ anchor)
        {
            var offset = ToModel(tag.Head);
            return new TagLayout
            {
                TagTypeId = tag.TagTypeId,
                Anchor = anchor,
                Head = anchor + offset,
                Direction = offset.GetLength() > 1e-9 ? offset.Normalize() : _view.RightDirection,
                RotationAngle = tag.Orientation == TagOrientation.AnyModelDirection ? tag.Angle : 0.0,
                IsFixed = true,
                LeaderElbow = tag.LeaderElbow == null ? null : anchor + ToModel(tag.LeaderElbow.Value),
                LeaderEnd = tag.LeaderEnd == null ? null : anchor + ToModel(tag.LeaderEnd.Value)
            };
        }

        private static TagLayoutSettings ToSettings(LearnedTag tag)
        {
            return new TagLayoutSettings
            {
                TagTypeId = tag.TagTypeId,
                Orientation = tag.Orientation,
                HasLeader = tag.HasLeader,
                LeaderEndCondition = tag.LeaderEndCondition
            };
        }

        private XYZ ToModel(PaperPoint point)
        {
            var scale = Math.Max(1, _view.Scale);
            return _view.RightDirection.Multiply(point.X * scale) + _view.UpDirection.Multiply(point.Y * scale);
        }

        private sealed class PlannedTag
        {
            public TagLayout Layout { get; set; }
            public TagLayoutSettings Settings { get; set; }
        }
    }

    public class LearnedTagResult
    {
        public int TagCount { get; set; }

        /// <summary>False when no free place was found.</summary>
        public bool CollisionFree { get; set; } = true;

        /// <summary>False when Revit refused a tag type.</summary>
        public bool TypesApplied { get; set; } = true;

        /// <summary>True when the element has no value for its tags, so they were left out.</summary>
        public bool HasNoValue { get; set; }

        /// <summary>Why the element, or one of its tags, could not be tagged; null when all went well.</summary>
        public string Error { get; set; }
    }
}
