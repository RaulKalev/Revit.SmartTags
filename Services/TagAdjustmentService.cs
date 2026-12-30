using Autodesk.Revit.DB;
using SmartTags.Models;
using System;
using System.Collections.Generic;
using System.Linq;

namespace SmartTags.Services
{
    /// <summary>
    /// Places existing tags again with the current settings, through the same steps as new tags
    /// (<see cref="TagLayoutService"/>).
    /// </summary>
    public class TagAdjustmentService
    {
        public TagLayoutSettings Settings { get; set; }

        /// <summary>
        /// True gives every tag of the chosen tag category the chosen tag type. False keeps each tag's own type, except
        /// that the chosen type and its direction variants still follow the placement direction.
        /// </summary>
        public bool ApplyChosenTagType { get; set; }

        /// <summary>
        /// Adjusts one tag. A change too small to see is undone, so the tag also keeps what the settings do not cover,
        /// such as a bent leader. Needs an open transaction.
        /// </summary>
        /// <param name="detector">All obstacles except the tags still to be adjusted; null without collision avoidance.</param>
        /// <exception cref="InvalidOperationException">The tagged element is gone; the tag stays as it was.</exception>
        public TagAdjustmentProposal Adjust(Document doc, View view, IndependentTag tag, TagCollisionDetector detector)
        {
            var target = TagTarget.FromTag(doc, tag);
            var layout = target == null ? null : TagLayoutService.Compute(target, view, Settings, ResolveTagType(tag));
            if (layout == null)
            {
                throw new InvalidOperationException("The tagged element was not found.");
            }

            var oldState = new TagStateSnapshot(tag);
            using (var adjusting = new SubTransaction(doc))
            {
                adjusting.Start();
                TagLayoutService.Reset(tag, Settings);
                var result = TagLayoutService.Apply(doc, view, tag, target, layout, Settings, detector);

                var proposal = new TagAdjustmentProposal(oldState, new TagStateSnapshot(tag), result);
                if (proposal.IsSignificantChange(view.ViewDirection))
                {
                    // Revit may correct the position while regenerating, back to where the tag was
                    doc.Regenerate();
                    proposal = new TagAdjustmentProposal(oldState, new TagStateSnapshot(tag), result);
                }

                if (proposal.IsSignificantChange(view.ViewDirection))
                {
                    adjusting.Commit();
                }
                else
                {
                    adjusting.RollBack();
                }

                return proposal;
            }
        }

        /// <summary>Tags in a fixed order, so that repeating the command gives the same result.</summary>
        public static List<IndependentTag> InPlacementOrder(IEnumerable<IndependentTag> tags)
        {
            var ordered = tags.ToList();
            ordered.Sort((a, b) => a.Id.Compare(b.Id));
            return ordered;
        }

        /// <summary>
        /// Obstacles for a run over these tags; null when collision avoidance is off. The tags themselves are left out:
        /// each one counts from the moment it has its new place.
        /// </summary>
        public TagCollisionDetector CreateCollisionDetector(Document doc, View view, IEnumerable<IndependentTag> tags)
        {
            if (!Settings.EnableCollisionDetection)
            {
                return null;
            }

            var detector = new TagCollisionDetector(view, Settings.CollisionGapMillimeters);
            detector.CollectObstacles(doc, new HashSet<ElementId>(tags.Select(tag => tag.Id)));
            return detector;
        }

        private ElementId ResolveTagType(IndependentTag tag)
        {
            var currentTypeId = tag.GetTypeId();
            if (Settings.TagTypeId == ElementId.InvalidElementId || tag.Category?.Id != Settings.TagCategoryId)
            {
                return currentTypeId;
            }

            return ApplyChosenTagType || IsChosenTypeOrVariant(currentTypeId) ? Settings.ResolveTagType() : currentTypeId;
        }

        private bool IsChosenTypeOrVariant(ElementId typeId)
        {
            var resolver = Settings.DirectionResolver;
            return typeId == Settings.TagTypeId || (resolver != null && (
                typeId == resolver.LeftTagTypeId ||
                typeId == resolver.RightTagTypeId ||
                typeId == resolver.UpTagTypeId ||
                typeId == resolver.DownTagTypeId));
        }
    }
}
