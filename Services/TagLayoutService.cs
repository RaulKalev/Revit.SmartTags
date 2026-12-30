using Autodesk.Revit.DB;
using System;

namespace SmartTags.Services
{
    /// <summary>
    /// The placement steps that Tag all, Tag selected, Select and Retag have in common: work out where a tag goes, create
    /// it, and move it there. All calls need an open transaction.
    /// </summary>
    public static class TagLayoutService
    {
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
            using (var placing = new SubTransaction(doc))
            {
                placing.Start();
                try
                {
                    var layout = Compute(target, view, settings, tagTypeId);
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

            // Calculate safe minimum distance based on element size
            var elementBounds = target.GetBoundingBox(view);
            var elementRadius = elementBounds != null
                ? (elementBounds.Max - elementBounds.Min).GetLength() / 2.0
                : 0.5; // Default 0.5 feet if no bounds
            var safeMinimumOffset = Math.Max(elementRadius + 0.5, settings.MinimumOffsetMillimeters / 304.8);

            // The leader length sets the distance even when the leader line is off; without a length the tag keeps the
            // safe minimum distance
            var leaderLength = Math.Max(0, settings.AttachedLength + settings.FreeLength) * Math.Max(1, view.Scale);

            return new TagLayout
            {
                TagTypeId = tagTypeId,
                Anchor = anchor,
                Head = anchor + offsetDirection.Multiply(leaderLength > 0 ? leaderLength : safeMinimumOffset),
                SafeMinimumOffset = safeMinimumOffset,
                RotationAngle = TagTypeOrientationResolver.ResolveOrientation(
                    settings.Angle,
                    settings.DetectElementRotation,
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
        /// Gives a new or <see cref="Reset"/> tag its type, position, rotation and leader. With a detector the tag moves
        /// clear of obstacles.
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

            if (detector != null)
            {
                var tagBox = MeasureTagBox(doc, view, tag, layout, detector);
                if (tagBox != null)
                {
                    var freeHead = detector.FindValidPosition(layout.Anchor, head, tagBox, target, layout.SafeMinimumOffset, out var collisionFree);
                    if ((freeHead - head).GetLength() > 1e-6 && TryChange(() => tag.TagHeadPosition = freeHead))
                    {
                        head = freeHead;
                    }

                    result.CollisionFree = collisionFree;
                    result.Bounds = tagBox.Offset(head.DotProduct(view.RightDirection), head.DotProduct(view.UpDirection));
                    if (settings.HasLeader)
                    {
                        result.Bounds = result.Bounds.Include(
                            layout.Anchor.DotProduct(view.RightDirection),
                            layout.Anchor.DotProduct(view.UpDirection));
                    }
                }
            }

            // Apply rotation once, after all positioning is complete
            Rotate(doc, view, tag, head, layout.RotationAngle);

            // Disable leader AFTER all positioning/rotation complete to prevent Revit from resetting position
            if (!settings.HasLeader)
            {
                TryChange(() => tag.HasLeader = false);
            }

            return result;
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
                TryChange(() => tag.HasLeader = false);
                Rotate(doc, view, tag, tag.TagHeadPosition, layout.RotationAngle);
                doc.Regenerate();

                var head = tag.TagHeadPosition;
                var box = detector.GetTagBounds(tag)?.Offset(-head.DotProduct(view.RightDirection), -head.DotProduct(view.UpDirection));

                measuring.RollBack();
                return box;
            }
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
        public double SafeMinimumOffset { get; set; }
        public double RotationAngle { get; set; }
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
