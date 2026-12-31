using Autodesk.Revit.DB;
using System;
using System.Linq;

namespace SmartTags.Services
{
    /// <summary>
    /// Keeps what was learned from the tags of the active view's project. The tags are read again when another view is active
    /// or when a tag was added, moved, changed or deleted.
    /// </summary>
    public class LearnedTagCache
    {
        private long _tagState;

        /// <summary>What was learned last, or null.</summary>
        public LearnedTagModel Model { get; private set; }

        /// <param name="ignoreNewTags">True keeps what is known while the user goes through elements one by one.</param>
        public LearnedTagModel Get(Document doc, View view, bool ignoreNewTags = false)
        {
            var isKnown = Model != null && Model.IsFor(doc, view);
            if (isKnown && ignoreNewTags)
            {
                return Model;
            }

            var tagState = GetTagState(doc);
            if (!isKnown || tagState != _tagState)
            {
                Model = LearnedTagModel.Learn(doc, view);
                _tagState = tagState;
            }

            return Model;
        }

        private static long GetTagState(Document doc)
        {
            return new FilteredElementCollector(doc)
                .OfClass(typeof(IndependentTag))
                .Cast<IndependentTag>()
                .Aggregate(17L, (state, tag) => unchecked(state * 31 + GetState(tag)));
        }

        private static long GetState(IndependentTag tag)
        {
            try
            {
                var head = tag.TagHeadPosition;
                return unchecked((((tag.Id.GetHashCode() * 31L + tag.GetTypeId().GetHashCode()) * 31L + (int)tag.TagOrientation) * 31L +
                        Round(head.X)) * 31L + Round(head.Y) * 7L + Round(head.Z));
            }
            catch (Exception)
            {
                return tag.Id.GetHashCode();
            }
        }

        private static long Round(double feet)
        {
            return (long)Math.Round(feet * 1000.0);
        }
    }
}
