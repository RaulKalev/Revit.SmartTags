using Autodesk.Revit.DB;
using System;
using System.Collections.Generic;
using System.Linq;

namespace SmartTags.Services
{
    /// <summary>
    /// The drawn frame of tags such as an address in a rounded box. The bounding box Revit gives for a tag also covers the
    /// frames of all other types in its family, and the project does not tell which lines a type shows. The family does,
    /// so it is opened in the background once and closed again without changes.
    /// </summary>
    public static class TagFrameService
    {
        private static readonly Dictionary<string, Dictionary<string, TagCollisionDetector.ObstacleBounds>> FramesByFamily =
            new Dictionary<string, Dictionary<string, TagCollisionDetector.ObstacleBounds>>();

        /// <summary>Forgets all frames, so that families edited since then are read again.</summary>
        public static void Clear()
        {
            FramesByFamily.Clear();
        }

        /// <summary>
        /// Reads the frames of a tag type and, on request, of all tags in the view. Must run outside a transaction, because
        /// Revit does not open families within one.
        /// </summary>
        public static void Load(Document doc, View view, ElementId tagTypeId, bool includeTagsInView)
        {
            var typeIds = new HashSet<ElementId> { tagTypeId };
            if (includeTagsInView)
            {
                typeIds.UnionWith(new FilteredElementCollector(doc, view.Id)
                    .OfClass(typeof(IndependentTag))
                    .Select(tag => tag.GetTypeId()));
            }

            foreach (var family in typeIds.Select(id => (doc.GetElement(id) as FamilySymbol)?.Family).Where(family => family != null))
            {
                var key = GetKey(family);
                if (!FramesByFamily.ContainsKey(key))
                {
                    FramesByFamily[key] = ReadFrames(doc, family);
                }
            }
        }

        /// <summary>The frame of a tag type on paper, relative to the tag head; null when it has none or was not loaded.</summary>
        public static TagCollisionDetector.ObstacleBounds GetFrame(Document doc, ElementId tagTypeId)
        {
            var type = doc.GetElement(tagTypeId) as FamilySymbol;
            return type?.Family != null &&
                   FramesByFamily.TryGetValue(GetKey(type.Family), out var frames) &&
                   frames.TryGetValue(type.Name, out var frame)
                ? frame
                : null;
        }

        private static string GetKey(Family family)
        {
            return family.Document.PathName + "|" + family.Document.Title + "|" + family.UniqueId + "|" + family.VersionGuid;
        }

        private static Dictionary<string, TagCollisionDetector.ObstacleBounds> ReadFrames(Document doc, Family family)
        {
            var frames = new Dictionary<string, TagCollisionDetector.ObstacleBounds>();
            Document familyDoc = null;
            try
            {
                if (!family.IsEditable || doc.IsModifiable)
                {
                    return frames;
                }

                familyDoc = doc.EditFamily(family);
                var view = new FilteredElementCollector(familyDoc)
                    .OfClass(typeof(View))
                    .Cast<View>()
                    .FirstOrDefault(candidate => candidate.ViewType == ViewType.DrawingSheet);
                var elements = new FilteredElementCollector(familyDoc).WhereElementIsNotElementType().ToList();
                var lines = elements.Where(element => element is FilledRegion || IsVisibleLine(element)).ToList();
                var labels = elements.OfType<TextElement>().ToList();

                foreach (FamilyType type in familyDoc.FamilyManager.Types)
                {
                    var frame = Combine(lines.Where(line => IsShown(familyDoc, line, type)), view);
                    if (frame != null && labels.Where(label => IsShown(familyDoc, label, type)).All(label => Surrounds(frame, label.Coord)))
                    {
                        frames[type.Name] = frame;
                    }
                }
            }
            catch (Exception)
            {
                // Without a frame the bounding box of the tag is used
                frames.Clear();
            }
            finally
            {
                Close(familyDoc);
            }

            return frames;
        }

        private static void Close(Document familyDoc)
        {
            try
            {
                familyDoc?.Close(false);
            }
            catch (Exception)
            {
                // Someone has the family open: it stays open for them
            }
        }

        private static bool IsVisibleLine(Element element)
        {
            // The outline of a filled region belongs to the region
            return element is CurveElement line &&
                   line.Category?.Id != new ElementId(BuiltInCategory.OST_SketchLines) &&
                   (line.LineStyle as GraphicsStyle)?.GraphicsStyleCategory?.Id != new ElementId(BuiltInCategory.OST_InvisibleLines);
        }

        private static bool IsShown(Document familyDoc, Element element, FamilyType type)
        {
            var visible = element.get_Parameter(BuiltInParameter.IS_VISIBLE_PARAM);
            if (visible == null)
            {
                return true;
            }

            var controlledBy = familyDoc.FamilyManager.GetAssociatedFamilyParameter(visible);
            return (controlledBy != null ? type.AsInteger(controlledBy) : visible.AsInteger()) != 0;
        }

        private static TagCollisionDetector.ObstacleBounds Combine(IEnumerable<Element> lines, View view)
        {
            TagCollisionDetector.ObstacleBounds frame = null;
            foreach (var box in lines.Select(line => line.get_BoundingBox(view)).Where(box => box != null))
            {
                frame = (frame ?? new TagCollisionDetector.ObstacleBounds(box.Min.X, box.Max.X, box.Min.Y, box.Max.Y))
                    .Include(box.Min.X, box.Min.Y)
                    .Include(box.Max.X, box.Max.Y);
            }

            return frame;
        }

        // A line under or beside the text is not a frame
        private static bool Surrounds(TagCollisionDetector.ObstacleBounds frame, XYZ point)
        {
            return point.X > frame.MinX && point.X < frame.MaxX && point.Y > frame.MinY && point.Y < frame.MaxY;
        }
    }
}
