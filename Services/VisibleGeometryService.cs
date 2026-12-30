using Autodesk.Revit.DB;
using System;
using System.Collections.Generic;

namespace SmartTags.Services
{
    /// <summary>
    /// Measures what a view really draws of a family instance. The bounding box Revit gives also covers invisible parts,
    /// such as symbols of other family types, and is often twice as large as the symbol on the drawing.
    /// </summary>
    public static class VisibleGeometryService
    {
        /// <summary>
        /// Bounding box of the visible geometry in the coordinates of the element's document; null when the element is not
        /// a family instance or shows nothing measurable.
        /// </summary>
        public static BoundingBoxXYZ GetBoundingBox(Element element, View view)
        {
            if (!(element is FamilyInstance))
            {
                return null;
            }

            try
            {
                var geometry = element.get_Geometry(new Options { View = view });
                if (geometry == null)
                {
                    return null;
                }

                var extents = new Extents();
                Include(geometry, element.Document, view, extents);
                return extents.ToBoundingBox();
            }
            catch (Exception)
            {
                // The caller still has the ordinary bounding box
                return null;
            }
        }

        private static void Include(GeometryElement geometry, Document doc, View view, Extents extents)
        {
            foreach (var item in geometry)
            {
                if (item.Visibility != Visibility.Visible || !IsShown(item, doc, view))
                {
                    continue;
                }

                switch (item)
                {
                    case GeometryInstance instance:
                        Include(instance.GetInstanceGeometry(), doc, view, extents);
                        break;
                    case Curve curve:
                        extents.Include(curve.Tessellate());
                        break;
                    case PolyLine polyLine:
                        extents.Include(polyLine.GetCoordinates());
                        break;
                    case Mesh mesh:
                        extents.Include(mesh.Vertices);
                        break;
                    case Solid solid:
                        foreach (Edge edge in solid.Edges)
                        {
                            extents.Include(edge.Tessellate());
                        }

                        break;
                }
            }
        }

        private static bool IsShown(GeometryObject item, Document doc, View view)
        {
            var category = (doc.GetElement(item.GraphicsStyleId) as GraphicsStyle)?.GraphicsStyleCategory;
            return category == null ||
                   (category.Id != new ElementId(BuiltInCategory.OST_InvisibleLines) && category.get_Visible(view));
        }

        private sealed class Extents
        {
            private XYZ _min;
            private XYZ _max;

            public void Include(IEnumerable<XYZ> points)
            {
                foreach (var point in points)
                {
                    _min = _min == null
                        ? point
                        : new XYZ(Math.Min(_min.X, point.X), Math.Min(_min.Y, point.Y), Math.Min(_min.Z, point.Z));
                    _max = _max == null
                        ? point
                        : new XYZ(Math.Max(_max.X, point.X), Math.Max(_max.Y, point.Y), Math.Max(_max.Z, point.Z));
                }
            }

            public BoundingBoxXYZ ToBoundingBox()
            {
                return _min == null ? null : new BoundingBoxXYZ { Min = _min, Max = _max };
            }
        }
    }
}
