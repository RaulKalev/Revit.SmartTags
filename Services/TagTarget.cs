using Autodesk.Revit.DB;
using System.Collections.Generic;
using System.Linq;

namespace SmartTags.Services
{
    /// <summary>
    /// An element to tag, in the host model or in a linked model. Positions and directions are given in host model
    /// coordinates, so callers do not need to know where the element lives.
    /// </summary>
    public sealed class TagTarget
    {
        private readonly Transform _linkTransform;
        private BoundingBoxXYZ _visibleBox;
        private ElementId _visibleBoxViewId;

        private TagTarget(Element element, RevitLinkInstance link)
        {
            Element = element;
            Link = link;
            _linkTransform = link?.GetTotalTransform();
        }

        public Element Element { get; }
        public RevitLinkInstance Link { get; }
        public bool IsLinked => Link != null;

        /// <summary>Identifies the element across the host and all links (link id is invalid for host elements).</summary>
        public (ElementId LinkId, ElementId ElementId) Key => (Link?.Id ?? ElementId.InvalidElementId, Element.Id);

        public static TagTarget FromHost(Element element)
        {
            return element == null ? null : new TagTarget(element, null);
        }

        public static TagTarget FromKey(Document doc, (ElementId LinkId, ElementId ElementId) key)
        {
            if (doc == null || key.ElementId == null || key.ElementId == ElementId.InvalidElementId)
            {
                return null;
            }

            if (key.LinkId == null || key.LinkId == ElementId.InvalidElementId)
            {
                return FromHost(doc.GetElement(key.ElementId));
            }

            // GetLinkDocument is null when the link is not loaded
            var link = doc.GetElement(key.LinkId) as RevitLinkInstance;
            var element = link?.GetLinkDocument()?.GetElement(key.ElementId);
            return element == null ? null : new TagTarget(element, link);
        }

        public static TagTarget FromReference(Document doc, Reference reference)
        {
            return reference == null ? null : FromKey(doc, GetKey(reference));
        }

        /// <summary>The first tagged element of a tag; null when it is gone or its link is not loaded.</summary>
        public static TagTarget FromTag(Document doc, IndependentTag tag)
        {
            return GetTaggedKeys(tag).Select(key => FromKey(doc, key)).FirstOrDefault(target => target != null);
        }

        public static (ElementId LinkId, ElementId ElementId) GetKey(Reference reference)
        {
            return reference.LinkedElementId != ElementId.InvalidElementId
                ? (reference.ElementId, reference.LinkedElementId)
                : (ElementId.InvalidElementId, reference.ElementId);
        }

        public static IEnumerable<(ElementId LinkId, ElementId ElementId)> GetTaggedKeys(IndependentTag tag)
        {
            return tag.GetTaggedElementIds().Select(id => id.LinkedElementId != ElementId.InvalidElementId
                ? (id.LinkInstanceId, id.LinkedElementId)
                : (ElementId.InvalidElementId, id.HostElementId));
        }

        /// <summary>The elements of a category that are visible in the view, optionally with those from loaded links.</summary>
        public static List<TagTarget> CollectInView(Document doc, View view, ElementId categoryId, bool includeLinks)
        {
            var targets = new FilteredElementCollector(doc, view.Id)
                .OfCategoryId(categoryId)
                .WhereElementIsNotElementType()
                .Select(FromHost)
                .ToList();

            if (includeLinks)
            {
                targets.AddRange(CollectFromLinks(doc, view, new ElementCategoryFilter(categoryId)));
            }

            return targets;
        }

        /// <summary>The elements of all loaded links that are visible in the host view and pass the filter.</summary>
        public static IEnumerable<TagTarget> CollectFromLinks(Document doc, View view, ElementFilter filter)
        {
            var links = new FilteredElementCollector(doc, view.Id)
                .OfClass(typeof(RevitLinkInstance))
                .Cast<RevitLinkInstance>()
                .Where(link => link.GetLinkDocument() != null)
                .ToList();

            foreach (var link in links)
            {
                List<Element> elements;
                try
                {
                    elements = new FilteredElementCollector(doc, view.Id, link.Id)
                        .WherePasses(filter)
                        .WhereElementIsNotElementType()
                        .ToList();
                }
                catch (Autodesk.Revit.Exceptions.ApplicationException)
                {
                    // The view cannot list this link's elements
                    continue;
                }

                foreach (var element in elements)
                {
                    yield return new TagTarget(element, link);
                }
            }
        }

        public Reference CreateReference()
        {
            var reference = new Reference(Element);
            return IsLinked ? reference.CreateLinkReference(Link) : reference;
        }

        public XYZ ToHostPoint(XYZ point)
        {
            return _linkTransform == null ? point : _linkTransform.OfPoint(point);
        }

        public XYZ ToHostDirection(XYZ direction)
        {
            return _linkTransform == null ? direction : _linkTransform.OfVector(direction);
        }

        /// <summary>
        /// Bounding box in host coordinates. The host view has no box for a linked element, so its model box is used.
        /// </summary>
        public BoundingBoxXYZ GetBoundingBox(View view)
        {
            var box = Element.get_BoundingBox(IsLinked ? null : view);
            if (box == null || _linkTransform == null)
            {
                return box;
            }

            var corners = GetCorners(box).Select(ToHostPoint).ToList();
            return new BoundingBoxXYZ
            {
                Min = new XYZ(corners.Min(c => c.X), corners.Min(c => c.Y), corners.Min(c => c.Z)),
                Max = new XYZ(corners.Max(c => c.X), corners.Max(c => c.Y), corners.Max(c => c.Z))
            };
        }

        /// <summary>
        /// The box around what the view really draws of the element. Linked elements and elements that cannot be measured
        /// give their bounding box.
        /// </summary>
        public BoundingBoxXYZ GetVisibleBox(View view)
        {
            if (_visibleBoxViewId != view.Id)
            {
                _visibleBox = (IsLinked ? null : VisibleGeometryService.GetBoundingBox(Element, view)) ?? GetBoundingBox(view);
                _visibleBoxViewId = view.Id;
            }

            return _visibleBox;
        }

        public static IEnumerable<XYZ> GetCorners(BoundingBoxXYZ box)
        {
            foreach (var x in new[] { box.Min.X, box.Max.X })
            {
                foreach (var y in new[] { box.Min.Y, box.Max.Y })
                {
                    foreach (var z in new[] { box.Min.Z, box.Max.Z })
                    {
                        yield return new XYZ(x, y, z);
                    }
                }
            }
        }
    }
}
