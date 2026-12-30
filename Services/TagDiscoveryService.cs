using Autodesk.Revit.DB;
using System.Collections.Generic;
using System.Linq;

namespace SmartTags.Services
{
    public static class TagDiscoveryService
    {
        /// <summary>
        /// SmartTags-managed tags in the view that are selected themselves or tag one of the selected elements.
        /// </summary>
        /// <param name="selectedKeys">Selected tags and elements (see <see cref="TagTarget.Key"/>).</param>
        public static List<IndependentTag> FindTagsForSelection(
            Document doc,
            View view,
            ICollection<(ElementId LinkId, ElementId ElementId)> selectedKeys)
        {
            var selected = new HashSet<(ElementId LinkId, ElementId ElementId)>(selectedKeys);

            return FindAllManagedTagsInView(doc, view)
                .Where(tag => selected.Contains((ElementId.InvalidElementId, tag.Id)) ||
                              TagTarget.GetTaggedKeys(tag).Any(selected.Contains))
                .ToList();
        }

        public static List<IndependentTag> FindAllManagedTagsInView(Document doc, View view)
        {
            var result = new List<IndependentTag>();

            if (doc == null || view == null)
            {
                return result;
            }

            try
            {
                var allTagsInView = new FilteredElementCollector(doc, view.Id)
                    .OfClass(typeof(IndependentTag))
                    .Cast<IndependentTag>()
                    .ToList();

                foreach (var tag in allTagsInView)
                {
                    try
                    {
                        if (SmartTagMarkerStorage.IsManagedTag(tag))
                        {
                            result.Add(tag);
                        }
                    }
                    catch
                    {
                        continue;
                    }
                }
            }
            catch
            {
                return result;
            }

            return result;
        }
    }
}
