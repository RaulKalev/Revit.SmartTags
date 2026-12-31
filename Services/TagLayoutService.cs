using Autodesk.Revit.DB;
using System;
using System.Linq;

namespace SmartTags.Services
{
    /// <summary>
    /// The placement steps that Tag all, Tag selected, Select and Retag have in common: work out where a tag goes, create
    /// it, and move it there. All calls need an open transaction.
    /// </summary>
    public static class TagLayoutService
    {
        /// <summary>Room between an element and its tag on paper when the leader length does not set the distance.</summary>
        private const double ClearanceOnPaperMillimeters = 0.6;

        /// <summary>Tags an element. Returns null, and leaves nothing behind, when that fails.</summary>
        public static TagLayoutResult PlaceNew(
            Document doc,
            View view,
            TagTarget target,
            TagLayoutSettings settings,
            ElementId tagTypeId,
            TagCollisionDetector detector,
            out string error)
        {
            return PlaceNew(doc, view, target, settings, () => Compute(target, view, settings, tagTypeId), detector, out error);
        }

        /// <summary>Tags an element with a layout worked out by the caller; null from it means no position in this view.</summary>
        public static TagLayoutResult PlaceNew(
            Document doc,
            View view,
            TagTarget target,
            TagLayoutSettings settings,
            Func<TagLayout> getLayout,
            TagCollisionDetector detector,
            out string error)
        {
            using (var placing = new SubTransaction(doc))
            {
                placing.Start();
                try
                {
                    var layout = getLayout();
                    if (layout == null)
                    {
                        error = "The element has no position in this view.";
                    }
                    else
                    {
                        var tag = Create(doc, view, target, layout, settings, out error);
                        if (tag != null)
                        {
                            SmartTagMarkerStorage.MarkAsManaged(tag, target);
                            var result = Apply(doc, view, tag, target, layout, settings, detector);
                            placing.Commit();
                            return result;
                        }
                    }
                }
                catch (Exception ex)
                {
                    error = ex.Message;
                }

                if (placing.GetStatus() == TransactionStatus.Started)
                {
                    placing.RollBack();
                }

                return null;
            }
        }

        /// <summary>Works out the type, position and rotation of the tag for an element; null when it has no position.</summary>
        public static TagLayout Compute(TagTarget target, View view, TagLayoutSettings settings, ElementId tagTypeId)
        {
            if (!AnchorPointService.TryGetAnchorPoint(target, view, settings.AnchorPoint, out var anchor))
            {
                return null;
            }

            var usingDirectionOverride = tagTypeId != settings.TagTypeId && tagTypeId == settings.ResolveTagType();
            var offsetDirection = TagTypeOrientationResolver.ResolveOffsetDirection(
                TagTypeOrientationResolver.GetDirectionVector(view, settings.Direction),
                view,
                settings.DetectElementRotation,
                usingDirectionOverride,
                target,
                settings.Angle);

            // The leader length sets the distance even when the leader line is off. Without a length the tag goes right next
            // to the element, which needs the size of the tag and is done in Apply.
            var scale = Math.Max(1, view.Scale);
            var leaderLength = Math.Max(0, settings.AttachedLength + settings.FreeLength) * scale;
            var minimumDistance = leaderLength > 0 ? leaderLength : Math.Max(0, settings.MinimumOffsetMillimeters / 304.8);

            return new TagLayout
            {
                TagTypeId = tagTypeId,
                Anchor = anchor,
                Direction = offsetDirection,
                Head = anchor + offsetDirection.Multiply(minimumDistance),
                MinimumDistance = minimumDistance,
                Clearance = ClearanceOnPaperMillimeters / 304.8 * scale,
                IsNextToElement = leaderLength <= 0,

                // A tag with a fixed orientation goes to the side the element faces, but only a Model tag turns with it
                RotationAngle = TagTypeOrientationResolver.ResolveOrientation(
                    settings.Angle,
                    settings.DetectElementRotation && settings.Orientation == TagOrientation.AnyModelDirection,
                    usingDirectionOverride,
                    target,
                    view,
                    offsetDirection)
            };
        }

        /// <summary>
        /// Creates a tag for <see cref="Apply"/> to place. The tag starts with a leader even when none is wanted: without one
        /// Revit puts the tag on the element whatever position is asked for.
        /// </summary>
        private static IndependentTag Create(Document doc, View view, TagTarget target, TagLayout layout, TagLayoutSettings settings, out string error)
        {
            error = null;
            if (layout.IsFixed)
            {
                try
                {
                    // The type is in use on such an element already. It can be a multi-category tag, which TM_ADDBY_CATEGORY
                    // cannot create.
                    return IndependentTag.Create(doc, layout.TagTypeId, view.Id, target.CreateReference(), true, settings.Orientation, layout.Head);
                }
                catch (Exception)
                {
                }
            }

            try
            {
                return IndependentTag.Create(doc, view.Id, target.CreateReference(), true, TagMode.TM_ADDBY_CATEGORY, settings.Orientation, layout.Head);
            }
            catch (Exception ex)
            {
                error = ex.Message;
            }

            if (settings.Orientation != TagOrientation.Horizontal)
            {
                try
                {
                    return IndependentTag.Create(doc, view.Id, target.CreateReference(), true, TagMode.TM_ADDBY_CATEGORY, TagOrientation.Horizontal, layout.Head);
                }
                catch (Exception)
                {
                }
            }

            return null;
        }

        /// <summary>
        /// Brings an existing tag into the state of a newly created one (straight leader, chosen orientation, not
        /// rotated), so that <see cref="Apply"/> places it like a new tag.
        /// </summary>
        public static void Reset(IndependentTag tag, TagLayoutSettings settings)
        {
            TryChange(() =>
            {
                // The angle can only be set in the Model orientation
                if (Math.Abs(tag.RotationAngle) > 1e-9)
                {
                    tag.TagOrientation = TagOrientation.AnyModelDirection;
                    tag.RotationAngle = 0;
                }
            });
            TryChange(() => tag.TagOrientation = settings.Orientation);
            TryChange(() => tag.HasLeader = false);
            TryChange(() => tag.HasLeader = true);
        }

        /// <summary>
        /// Gives a new or <see cref="Reset"/> tag its type, position, rotation and leader. With obstacles collected in the
        /// detector the tag moves clear of them.
        /// </summary>
        public static TagLayoutResult Apply(
            Document doc,
            View view,
            IndependentTag tag,
            TagTarget target,
            TagLayout layout,
            TagLayoutSettings settings,
            TagCollisionDetector detector)
        {
            var result = new TagLayoutResult { TypeApplied = true, CollisionFree = true };
            var head = layout.Head;

            TryChange(() => tag.TagHeadPosition = head);

            // Set leader end condition if tag has a leader (before disabling it)
            if (settings.HasLeader)
            {
                TryChange(() => tag.LeaderEndCondition = settings.LeaderEndCondition);
            }

            if (layout.TagTypeId != ElementId.InvalidElementId && tag.GetTypeId() != layout.TagTypeId)
            {
                result.TypeApplied = TryChange(() => tag.ChangeTypeId(layout.TagTypeId));
            }

            var measurer = detector ?? new TagCollisionDetector(view, 0);
            var tagBox = layout.TagBox ??
                         (detector != null || layout.IsNextToElement ? MeasureTagBox(doc, view, tag, layout, measurer) : null);
            if (tagBox != null && layout.IsNextToElement)
            {
                var distance = measurer.GetDistanceToClear(layout.Anchor, layout.Direction, tagBox, target, layout.Clearance);
                var closeHead = layout.Anchor + layout.Direction.Multiply(Math.Max(layout.MinimumDistance, distance));
                if (TryChange(() => tag.TagHeadPosition = closeHead))
                {
                    head = closeHead;
                }
            }

            if (detector != null && tagBox != null)
            {
                if (!layout.IsFixed)
                {
                    var freeHead = detector.FindValidPosition(
                        layout.Anchor, head, tagBox, target, layout.Clearance, layout.MinimumDistance, out var collisionFree);
                    if ((freeHead - head).GetLength() > 1e-6 && TryChange(() => tag.TagHeadPosition = freeHead))
                    {
                        head = freeHead;
                    }

                    result.CollisionFree = collisionFree;
                }

                result.Bounds = tagBox.Offset(head.DotProduct(view.RightDirection), head.DotProduct(view.UpDirection));
                if (settings.HasLeader)
                {
                    result.Bounds = result.Bounds.Include(
                        layout.Anchor.DotProduct(view.RightDirection),
                        layout.Anchor.DotProduct(view.UpDirection));
                }
            }

            // Apply rotation once, after all positioning is complete
            Rotate(doc, view, tag, head, layout.RotationAngle);

            // Disable leader AFTER all positioning/rotation complete to prevent Revit from resetting position
            if (!settings.HasLeader)
            {
                TryChange(() => tag.HasLeader = false);
            }
            else if ((head - layout.Head).GetLength() < 1e-6)
            {
                ShapeLeader(tag, layout);
            }

            return result;
        }

        private static void ShapeLeader(IndependentTag tag, TagLayout layout)
        {
            if (layout.LeaderEnd == null && layout.LeaderElbow == null)
            {
                return;
            }

            var reference = tag.GetTaggedReferences().FirstOrDefault();
            if (layout.LeaderEnd != null)
            {
                TryChange(() => tag.SetLeaderEnd(reference, layout.LeaderEnd));
            }

            if (layout.LeaderElbow != null)
            {
                TryChange(() => tag.SetLeaderElbow(reference, layout.LeaderElbow));
            }
        }

        /// <summary>
        /// The size and the text a tag would have on an element. The tag is only created for measuring and removed again.
        /// Null, with an error, when Revit refuses it.
        /// </summary>
        public static TagMeasurement MeasureNew(
            Document doc, View view, TagTarget target, TagLayout layout, TagLayoutSettings settings, TagCollisionDetector detector, out string error)
        {
            using (var measuring = new SubTransaction(doc))
            {
                measuring.Start();
                TagMeasurement result = null;
                var tag = Create(doc, view, target, layout, settings, out error);
                if (tag != null)
                {
                    TryChange(() => tag.TagHeadPosition = layout.Head);
                    TryChange(() => tag.ChangeTypeId(layout.TagTypeId));
                    result = new TagMeasurement { Box = ReadTagBox(doc, view, tag, layout, detector), HasText = HasText(tag) };
                }

                measuring.RollBack();
                return result;
            }
        }

        /// <summary>False when the tagged element has no value for the tag: Revit then shows nothing or a question mark.</summary>
        public static bool HasText(IndependentTag tag)
        {
            try
            {
                return !string.IsNullOrWhiteSpace((tag.TagText ?? string.Empty).Replace("?", string.Empty));
            }
            catch (Exception)
            {
                return true; // Not readable for elements in links
            }
        }

        /// <summary>
        /// The tag's final size relative to its head. The bounding box of a tag includes its leader, so the leader is
        /// taken off and the tag is rotated just for measuring, and both are undone.
        /// </summary>
        private static TagCollisionDetector.ObstacleBounds MeasureTagBox(
            Document doc, View view, IndependentTag tag, TagLayout layout, TagCollisionDetector detector)
        {
            using (var measuring = new SubTransaction(doc))
            {
                measuring.Start();
                var box = ReadTagBox(doc, view, tag, layout, detector);
                measuring.RollBack();
                return box;
            }
        }

        private static TagCollisionDetector.ObstacleBounds ReadTagBox(
            Document doc, View view, IndependentTag tag, TagLayout layout, TagCollisionDetector detector)
        {
            TryChange(() => tag.HasLeader = false);
            Rotate(doc, view, tag, tag.TagHeadPosition, layout.RotationAngle);
            doc.Regenerate();

            var head = tag.TagHeadPosition;
            return detector.GetTagBounds(tag)?.Offset(-head.DotProduct(view.RightDirection), -head.DotProduct(view.UpDirection));
        }

        private static void Rotate(Document doc, View view, IndependentTag tag, XYZ head, double angle)
        {
            if (Math.Abs(angle) < 1e-9)
            {
                return;
            }

            if (tag.TagOrientation == TagOrientation.AnyModelDirection && TryChange(() => tag.RotationAngle = angle))
            {
                return;
            }

            TryChange(() => ElementTransformUtils.RotateElement(doc, tag.Id, Line.CreateBound(head, head + view.ViewDirection), angle));
        }

        // Revit refuses some changes depending on the tag family. The rest of the placement still applies then.
        private static bool TryChange(Action change)
        {
            try
            {
                change();
                return true;
            }
            catch (Exception)
            {
                return false;
            }
        }
    }

    public class TagLayout
    {
        public ElementId TagTypeId { get; set; }
        public XYZ Anchor { get; set; }
        public XYZ Head { get; set; }
        public XYZ Direction { get; set; }

        /// <summary>Smallest distance from the anchor to the head.</summary>
        public double MinimumDistance { get; set; }

        /// <summary>Smallest distance between the element and the tag.</summary>
        public double Clearance { get; set; }

        /// <summary>True when no leader length is set, so that the size of the tag and the element gives the distance.</summary>
        public bool IsNextToElement { get; set; }
        public double RotationAngle { get; set; }

        /// <summary>True when the head stays where it is, because the caller has already checked that place.</summary>
        public bool IsFixed { get; set; }

        /// <summary>The tag's box relative to its head when the caller has measured it, else null.</summary>
        public TagCollisionDetector.ObstacleBounds TagBox { get; set; }

        /// <summary>Where the leader bends and ends; null leaves that to Revit.</summary>
        public XYZ LeaderElbow { get; set; }
        public XYZ LeaderEnd { get; set; }
    }

    public class TagMeasurement
    {
        /// <summary>The tag's box relative to its head, in view-plane coordinates; null when it could not be measured.</summary>
        public TagCollisionDetector.ObstacleBounds Box { get; set; }
        public bool HasText { get; set; }
    }

    public class TagLayoutResult
    {
        /// <summary>False when Revit refused the tag type.</summary>
        public bool TypeApplied { get; set; }

        /// <summary>False when no free position was found (the tag then covers as little as possible).</summary>
        public bool CollisionFree { get; set; }

        /// <summary>The room the placed tag takes up, for <see cref="TagCollisionDetector.AddNewTag"/>; null without collision avoidance.</summary>
        public TagCollisionDetector.ObstacleBounds Bounds { get; set; }
    }
}
