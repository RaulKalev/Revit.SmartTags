using Autodesk.Revit.DB;
using System.Collections.Generic;
using System.Linq;

namespace SmartTags.Services
{
    public static class TagExistenceChecker
    {
        /// <summary>
        /// Keys (see <see cref="TagTarget.Key"/>) of the host and linked elements tagged in the view by tags of the given
        /// tag category (any category when invalid). Collect once and test many elements, e.g. for Tag All with
        /// "Skip tagged".
        /// </summary>
        public static HashSet<(ElementId LinkId, ElementId ElementId)> GetTaggedKeysInView(Document doc, View view, ElementId tagCategoryId)
        {
            var taggedKeys = new HashSet<(ElementId LinkId, ElementId ElementId)>();
            if (doc == null || view == null)
            {
                return taggedKeys;
            }

            try
            {
                var tagsInView = new FilteredElementCollector(doc, view.Id)
                    .OfClass(typeof(IndependentTag))
                    .Cast<IndependentTag>()
                    .ToList();

                foreach (var tag in tagsInView)
                {
                    try
                    {
                        if (tagCategoryId != null && tagCategoryId != ElementId.InvalidElementId)
                        {
                            if (tag.Category == null || tag.Category.Id != tagCategoryId)
                            {
                                continue;
                            }
                        }

                        taggedKeys.UnionWith(TagTarget.GetTaggedKeys(tag));
                    }
                    catch
                    {
                        continue;
                    }
                }
            }
            catch
            {
            }

            return taggedKeys;
        }
    }
}
