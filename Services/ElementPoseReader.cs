using Autodesk.Revit.DB;
using SmartTags.Models;
using System;
using System.Collections.Generic;
using System.Linq;

namespace SmartTags.Services
{
    /// <summary>Reads what the place of a tag can depend on: where an element is, how it stands and its Yes/No parameters.</summary>
    public static class ElementPoseReader
    {
        /// <summary>
        /// The point tags are measured from: the insertion point, which is the same spot in every instance of a type.
        /// </summary>
        public static bool TryGetPosition(TagTarget target, View view, out XYZ position)
        {
            position = null;
            if (target.Element.Location is LocationPoint point)
            {
                position = target.ToHostPoint(point.Point);
            }
            else if (target.Element.Location is LocationCurve curve && curve.Curve?.IsBound == true)
            {
                position = target.ToHostPoint(curve.Curve.Evaluate(0.5, true));
            }
            else
            {
                var box = target.GetBoundingBox(view);
                position = box == null ? null : (box.Min + box.Max) / 2.0;
            }

            return position != null;
        }

        /// <summary>
        /// The direction of an element in the view. A family on a wall can have its facing direction point up; then the
        /// direction out of the wall takes its place.
        /// </summary>
        public static ElementPose GetPose(TagTarget target, View view)
        {
            var inView = GetDirections(target.Element)
                .Where(direction => direction != null && direction.GetLength() > 1e-6)
                .Select(direction => target.ToHostDirection(direction).Normalize())
                .Select(direction => (X: direction.DotProduct(view.RightDirection), Y: direction.DotProduct(view.UpDirection)))
                .Where(direction => Math.Sqrt(direction.X * direction.X + direction.Y * direction.Y) > 0.5)
                .ToList();

            if (inView.Count == 0)
            {
                return new ElementPose(0, false);
            }

            var first = inView[0];
            var isMirrored = inView.Count > 1 && first.X * inView[1].Y - first.Y * inView[1].X < 0;
            return new ElementPose(Math.Atan2(first.Y, first.X), isMirrored);
        }

        private static IEnumerable<XYZ> GetDirections(Element element)
        {
            if (element is FamilyInstance instance)
            {
                return new[] { instance.HandOrientation, instance.FacingOrientation, instance.GetTotalTransform().BasisZ };
            }

            if (element.Location is LocationCurve curve && curve.Curve?.IsBound == true)
            {
                return new[] { curve.Curve.GetEndPoint(1) - curve.Curve.GetEndPoint(0) };
            }

            return Enumerable.Empty<XYZ>();
        }

        public static Dictionary<string, bool> GetFlags(Element element)
        {
            var flags = new Dictionary<string, bool>();
            foreach (Parameter parameter in element.Parameters)
            {
                if (parameter.StorageType == StorageType.Integer &&
                    parameter.HasValue &&
                    parameter.Definition?.GetDataType() == SpecTypeId.Boolean.YesNo)
                {
                    flags[parameter.Definition.Name] = parameter.AsInteger() != 0;
                }
            }

            return flags;
        }
    }
}
