using Autodesk.Revit.DB;
using System;
using System.Collections.Generic;
using System.Linq;

namespace SmartTags.Services
{
    public class TagCollisionDetector
    {
        private readonly View _view;
        private readonly double _gapInFeet;
        private List<ObstacleBounds> _obstacles = new List<ObstacleBounds>();
        private List<ObstacleBounds> _newlyCreatedTags = new List<ObstacleBounds>();
        private SpatialIndex2D _spatialIndex;
        private SpatialIndex2D _newTagsIndex;

        /// <summary>
        /// Categories a tag must not cover. Only elements that show as objects in a 2D view belong here: floors, roofs
        /// and ceilings span the whole plan and would leave no free position. Compared by category id, which is the
        /// same in every Revit language.
        /// </summary>
        private static readonly BuiltInCategory[] ObstacleCategories =
        {
            BuiltInCategory.OST_Walls,
            BuiltInCategory.OST_Doors,
            BuiltInCategory.OST_Windows,
            BuiltInCategory.OST_Columns,
            BuiltInCategory.OST_StructuralColumns,
            BuiltInCategory.OST_StructuralFraming,
            BuiltInCategory.OST_Furniture,
            BuiltInCategory.OST_FurnitureSystems,
            BuiltInCategory.OST_Casework,
            BuiltInCategory.OST_GenericModel,
            BuiltInCategory.OST_SpecialityEquipment,
            BuiltInCategory.OST_DetailComponents,
            BuiltInCategory.OST_DuctCurves,
            BuiltInCategory.OST_DuctTerminal,
            BuiltInCategory.OST_PipeCurves,
            BuiltInCategory.OST_PlumbingFixtures,
            BuiltInCategory.OST_Sprinklers,
            BuiltInCategory.OST_MechanicalEquipment,
            BuiltInCategory.OST_CableTray,
            BuiltInCategory.OST_Conduit,
            BuiltInCategory.OST_ElectricalEquipment,
            BuiltInCategory.OST_ElectricalFixtures,
            BuiltInCategory.OST_LightingFixtures,
            BuiltInCategory.OST_LightingDevices,
            BuiltInCategory.OST_FireAlarmDevices,
            BuiltInCategory.OST_DataDevices,
            BuiltInCategory.OST_SecurityDevices,
            BuiltInCategory.OST_CommunicationDevices,
            BuiltInCategory.OST_TelephoneDevices,
            BuiltInCategory.OST_NurseCallDevices,
            BuiltInCategory.OST_AudioVisualDevices
        };

        private const int AngularSamples = 16;

        // Performance diagnostics
        private int _collisionChecksPerformed = 0;
        private int _spatialFilteredChecks = 0;

        public TagCollisionDetector(View view, double gapInMillimeters)
        {
            _view = view ?? throw new ArgumentNullException(nameof(view));
            _gapInFeet = MillimetersToFeet(gapInMillimeters);

            // Cell size ~5 feet for good spatial partitioning
            _spatialIndex = new SpatialIndex2D(5.0);
            _newTagsIndex = new SpatialIndex2D(5.0);
        }

        /// <summary>
        /// Collects everything visible in the view that a tag must stay clear of: tags, and elements of the obstacle
        /// categories in the host model and in loaded links.
        /// </summary>
        /// <param name="excludeTagIds">Tags that are about to be placed again; they must not block themselves.</param>
        public void CollectObstacles(Document doc, HashSet<ElementId> excludeTagIds = null)
        {
            _obstacles.Clear();
            _spatialIndex.Clear();
            _collisionChecksPerformed = 0;
            _spatialFilteredChecks = 0;

            if (doc == null)
            {
                return;
            }

            var tags = new FilteredElementCollector(doc, _view.Id)
                .OfClass(typeof(IndependentTag))
                .Cast<IndependentTag>()
                .Where(tag => IsVisible(tag) && (excludeTagIds == null || !excludeTagIds.Contains(tag.Id)));

            foreach (var tag in tags)
            {
                AddObstacle(GetTagBounds(tag));
            }

            var categoryFilter = new ElementMulticategoryFilter(ObstacleCategories);
            var hostElements = new FilteredElementCollector(doc, _view.Id)
                .WherePasses(categoryFilter)
                .WhereElementIsNotElementType()
                .Where(IsVisible)
                .Select(TagTarget.FromHost);

            foreach (var target in hostElements.Concat(TagTarget.CollectFromLinks(doc, _view, categoryFilter)))
            {
                // Measuring the drawn symbol takes time, so that waits until a tag comes near the element
                var boxes = GetBounds(target, false);
                if (boxes.Count == 1)
                {
                    boxes[0].MeasureVisible = () => GetBounds(target, true).FirstOrDefault();
                }

                boxes.ForEach(box => box.Owner = target.Key);
                boxes.ForEach(AddObstacle);
            }
        }

        private bool IsVisible(Element element)
        {
            try
            {
                return !element.IsHidden(_view) && element.Category != null && element.Category.get_Visible(_view);
            }
            catch (Exception)
            {
                return false;
            }
        }

        private void AddObstacle(ObstacleBounds bounds)
        {
            if (bounds != null)
            {
                _obstacles.Add(bounds);
                _spatialIndex.AddObstacle(bounds);
            }
        }

        /// <summary>
        /// Finds the head position for a tag: the intended one when it is free, else the closest one on another side of the
        /// element, else the closest free one around it, else the one that covers the least.
        /// </summary>
        /// <param name="tagBox">The tag's box relative to its head, in view-plane coordinates.</param>
        /// <param name="host">The tagged element; the tag stays clear of it whatever its category.</param>
        /// <param name="clearance">Smallest distance between the tag and the element for positions other than the intended one.</param>
        /// <param name="minDistance">Smallest distance from the anchor to the head for those positions.</param>
        public XYZ FindValidPosition(
            XYZ anchor,
            XYZ intendedHead,
            ObstacleBounds tagBox,
            TagTarget host,
            double clearance,
            double minDistance,
            out bool foundValidPosition)
        {
            var right = _view.RightDirection;
            var up = _view.UpDirection;
            var offset = intendedHead - anchor;
            var offsetX = offset.DotProduct(right);
            var offsetY = offset.DotProduct(up);
            var distance = Math.Sqrt(offsetX * offsetX + offsetY * offsetY);

            var minRadius = Math.Max(distance, 0.5);
            var maxRadius = GetSearchRadius(distance);
            var radiusStep = Math.Max(0.1, _view.Scale / 300.0); // about 1 mm on paper

            var search = new PositionSearch(
                this,
                tagBox.Offset(anchor.DotProduct(right), anchor.DotProduct(up)),
                anchor.DotProduct(right),
                anchor.DotProduct(up),
                GetBounds(host, true),
                2.0 * maxRadius);

            foundValidPosition = true;
            if (search.IsFree(offsetX, offsetY))
            {
                return intendedHead;
            }

            if (distance > 1e-9)
            {
                var directionX = offsetX / distance;
                var directionY = offsetY / distance;

                // Only the tagged element in the way: move on in the chosen direction rather than to another side
                var push = search.GetDistanceToClearHost(offsetX, offsetY, directionX, directionY, GetClearance(clearance));
                if (push > 0 && push <= minRadius && search.IsFree(offsetX + directionX * push, offsetY + directionY * push))
                {
                    return ToHead(offsetX + directionX * push, offsetY + directionY * push);
                }

                // Then the opposite side and the two sides in between, each as close to the element as the chosen one
                foreach (var side in new[] { (-directionX, -directionY), (-directionY, directionX), (directionY, -directionX) })
                {
                    var reach = GetReach(side.Item1, side.Item2);
                    if (search.IsFree(side.Item1 * reach, side.Item2 * reach))
                    {
                        return ToHead(side.Item1 * reach, side.Item2 * reach);
                    }
                }
            }

            XYZ closest = null;
            var closestDistance = double.MaxValue;
            var leastCovering = intendedHead;
            var leastOverlap = search.GetOverlapArea(offsetX, offsetY);
            var leastOverlapDistance = 0.0;

            // Rings around the element, starting where the tag just clears it in each direction
            var reaches = Enumerable.Range(0, AngularSamples)
                .Select(i => GetReach(Math.Cos(2.0 * Math.PI * i / AngularSamples), Math.Sin(2.0 * Math.PI * i / AngularSamples)))
                .ToList();

            for (double extra = 0; extra <= maxRadius - minRadius; extra += radiusStep)
            {
                for (int i = 0; i < AngularSamples; i++)
                {
                    var angle = 2.0 * Math.PI * i / AngularSamples;
                    var x = (reaches[i] + extra) * Math.Cos(angle);
                    var y = (reaches[i] + extra) * Math.Sin(angle);
                    var fromIntended = Math.Sqrt((x - offsetX) * (x - offsetX) + (y - offsetY) * (y - offsetY));

                    if (search.IsFree(x, y))
                    {
                        if (fromIntended < closestDistance)
                        {
                            closestDistance = fromIntended;
                            closest = ToHead(x, y);
                        }
                    }
                    else if (closest == null)
                    {
                        var overlap = search.GetOverlapArea(x, y);
                        if (overlap < leastOverlap - 1e-9 ||
                            (overlap < leastOverlap + 1e-9 && fromIntended < leastOverlapDistance))
                        {
                            leastOverlap = overlap;
                            leastOverlapDistance = fromIntended;
                            leastCovering = ToHead(x, y);
                        }
                    }
                }

                // A tag belongs next to its element: the next ring is only for when this one is full
                if (closest != null)
                {
                    break;
                }
            }

            foundValidPosition = closest != null;
            return closest ?? leastCovering;

            double GetReach(double directionX, double directionY)
            {
                return Math.Max(minDistance, search.GetDistanceToClearHost(0, 0, directionX, directionY, GetClearance(clearance)));
            }

            XYZ ToHead(double x, double y)
            {
                return intendedHead + right.Multiply(x - offsetX) + up.Multiply(y - offsetY);
            }
        }

        private static double GetSearchRadius(double distance)
        {
            return Math.Max(5.0, Math.Max(distance, 0.5) * 3.0);
        }

        /// <summary>True when a tag with its head at this place covers nothing.</summary>
        /// <param name="tagBox">The tag's box relative to its head, in view-plane coordinates.</param>
        /// <param name="mayTouchHost">True leaves the tagged element itself out.</param>
        public bool IsFree(XYZ anchor, XYZ head, ObstacleBounds tagBox, TagTarget host, bool mayTouchHost)
        {
            var anchorX = anchor.DotProduct(_view.RightDirection);
            var anchorY = anchor.DotProduct(_view.UpDirection);
            var offsetX = head.DotProduct(_view.RightDirection) - anchorX;
            var offsetY = head.DotProduct(_view.UpDirection) - anchorY;
            var search = new PositionSearch(
                this,
                tagBox.Offset(anchorX, anchorY),
                anchorX,
                anchorY,
                mayTouchHost ? new List<ObstacleBounds>() : GetBounds(host, true),
                2.0 * GetSearchRadius(Math.Sqrt(offsetX * offsetX + offsetY * offsetY)))
            {
                IgnoredOwner = mayTouchHost ? host.Key : ((ElementId, ElementId)?)null
            };
            return search.IsFree(offsetX, offsetY);
        }

        /// <summary>
        /// How far from the anchor the head has to be in a direction for the tag to stay clear of the tagged element.
        /// </summary>
        /// <param name="tagBox">The tag's box relative to its head, in view-plane coordinates.</param>
        public double GetDistanceToClear(XYZ anchor, XYZ direction, ObstacleBounds tagBox, TagTarget host, double clearance)
        {
            var anchorX = anchor.DotProduct(_view.RightDirection);
            var anchorY = anchor.DotProduct(_view.UpDirection);
            var search = new PositionSearch(this, tagBox.Offset(anchorX, anchorY), anchorX, anchorY, GetBounds(host, true), double.MaxValue);
            return search.GetDistanceToClearHost(
                0, 0, direction.DotProduct(_view.RightDirection), direction.DotProduct(_view.UpDirection), GetClearance(clearance));
        }

        // Overlaps counts the gap on both boxes; the small extra keeps the result just clear of the limit
        private double GetClearance(double clearance)
        {
            return Math.Max(clearance, 2.0 * _gapInFeet) + 1e-6;
        }

        /// <summary>Tracks a tag placed in this run, so that the next ones stay clear of it.</summary>
        public void AddNewTag(ObstacleBounds bounds)
        {
            if (bounds != null)
            {
                _newlyCreatedTags.Add(bounds);
                _newTagsIndex.AddObstacle(bounds);
            }
        }

        /// <summary>
        /// View-plane bounds of an element. A straight element at an angle to the view gives several boxes along its
        /// length: one box around a diagonal wall would block the rooms on both sides of it.
        /// </summary>
        /// <param name="visibleOnly">Measures what the view draws of the element instead of its larger bounding box.</param>
        private List<ObstacleBounds> GetBounds(TagTarget target, bool visibleOnly)
        {
            try
            {
                var bounds = GetViewPlaneBounds(visibleOnly ? target.GetVisibleBox(_view) : target.GetBoundingBox(_view));
                if (bounds == null)
                {
                    return new List<ObstacleBounds>();
                }

                if ((target.Element.Location as LocationCurve)?.Curve is Line line && line.IsBound)
                {
                    var start = target.ToHostPoint(line.GetEndPoint(0));
                    var end = target.ToHostPoint(line.GetEndPoint(1));
                    return bounds.SplitAlong(
                        start.DotProduct(_view.RightDirection),
                        start.DotProduct(_view.UpDirection),
                        end.DotProduct(_view.RightDirection),
                        end.DotProduct(_view.UpDirection));
                }

                return new List<ObstacleBounds> { bounds };
            }
            catch (Exception)
            {
                // Elements without usable geometry do not block tags
                return new List<ObstacleBounds>();
            }
        }

        private ObstacleBounds GetViewPlaneBounds(BoundingBoxXYZ bbox)
        {
            if (bbox == null)
            {
                return null;
            }

            var corners = TagTarget.GetCorners(bbox).ToList();
            var xs = corners.Select(corner => corner.DotProduct(_view.RightDirection)).ToList();
            var ys = corners.Select(corner => corner.DotProduct(_view.UpDirection)).ToList();

            return new ObstacleBounds(xs.Min(), xs.Max(), ys.Min(), ys.Max());
        }

        /// <summary>
        /// View-plane bounds of a tag as it is now, including its leader when it has one. A tag without a leader that shows
        /// its text in a frame gives the frame.
        /// </summary>
        public ObstacleBounds GetTagBounds(IndependentTag tag)
        {
            try
            {
                var bounds = GetViewPlaneBounds(tag.get_BoundingBox(_view));
                if (bounds != null)
                {
                    return (tag.HasLeader ? null : GetFrameBounds(tag, bounds)) ?? bounds;
                }

                // Fallback: tag head position with a small buffer (0.1 feet = ~30mm)
                const double buffer = 0.1;
                return new ObstacleBounds(-buffer, buffer, -buffer, buffer).Offset(
                    tag.TagHeadPosition.DotProduct(_view.RightDirection),
                    tag.TagHeadPosition.DotProduct(_view.UpDirection));
            }
            catch (Exception)
            {
                return null;
            }
        }

        /// <summary>The frame of a tag where it is now; null when it has none or the frame does not match the tag.</summary>
        private ObstacleBounds GetFrameBounds(IndependentTag tag, ObstacleBounds tagBounds)
        {
            var frame = TagFrameService.GetFrame(tag.Document, tag.GetTypeId());
            if (frame == null)
            {
                return null;
            }

            var angle = tag.TagOrientation == TagOrientation.Vertical
                ? Math.PI / 2.0
                : tag.TagOrientation == TagOrientation.AnyModelDirection ? tag.RotationAngle : 0.0;
            var head = tag.TagHeadPosition;
            var bounds = frame.Transform(Math.Max(1, _view.Scale), angle).Offset(
                head.DotProduct(_view.RightDirection),
                head.DotProduct(_view.UpDirection));

            const double tolerance = 0.01;
            var isInside = bounds.MinX > tagBounds.MinX - tolerance && bounds.MaxX < tagBounds.MaxX + tolerance &&
                           bounds.MinY > tagBounds.MinY - tolerance && bounds.MaxY < tagBounds.MaxY + tolerance;
            return isInside ? bounds : null;
        }

        private static double MillimetersToFeet(double mm)
        {
            // 1 foot = 304.8 millimeters (exact)
            return mm / 304.8;
        }

        /// <summary>
        /// Compute overlap area between two 2D rectangles
        /// </summary>
        private static double ComputeOverlapArea(ObstacleBounds a, ObstacleBounds b)
        {
            if (a == null || b == null)
            {
                return 0;
            }

            double overlapWidth = Math.Max(0, Math.Min(a.MaxX, b.MaxX) - Math.Max(a.MinX, b.MinX));
            double overlapHeight = Math.Max(0, Math.Min(a.MaxY, b.MaxY) - Math.Max(a.MinY, b.MinY));

            return overlapWidth * overlapHeight;
        }

        /// <summary>
        /// One tag looking for a place. Positions are offsets from the anchor in view-plane coordinates.
        /// </summary>
        private sealed class PositionSearch
        {
            private readonly TagCollisionDetector _detector;
            private readonly ObstacleBounds _boxAtAnchor;
            private readonly double _anchorX;
            private readonly double _anchorY;
            private readonly double _areaSize;
            private readonly List<ObstacleBounds> _host;

            public PositionSearch(TagCollisionDetector detector, ObstacleBounds boxAtAnchor, double anchorX, double anchorY,
                IEnumerable<ObstacleBounds> host, double areaSize)
            {
                _detector = detector;
                _boxAtAnchor = boxAtAnchor;
                _anchorX = anchorX;
                _anchorY = anchorY;
                _areaSize = areaSize;
                _host = host.Where(bounds => !IsSurroundingArea(bounds)).ToList();
            }

            /// <summary>Obstacles of this element do not count.</summary>
            public (ElementId LinkId, ElementId ElementId)? IgnoredOwner { get; set; }

            public bool IsFree(double x, double y)
            {
                var box = _boxAtAnchor.Offset(x, y);
                foreach (var obstacle in GetNearby(box))
                {
                    _detector._collisionChecksPerformed++;
                    if (box.Overlaps(obstacle, _detector._gapInFeet))
                    {
                        return false;
                    }
                }

                return true;
            }

            public double GetOverlapArea(double x, double y)
            {
                var box = _boxAtAnchor.Offset(x, y);
                return GetNearby(box).Sum(obstacle => ComputeOverlapArea(box, obstacle));
            }

            /// <summary>How far the tag must move in a direction to be clear of its host.</summary>
            public double GetDistanceToClearHost(double x, double y, double directionX, double directionY, double clearance)
            {
                // Every step passes the box that is in the way, and none comes back
                var distance = 0.0;
                foreach (var _ in _host)
                {
                    var box = _boxAtAnchor.Offset(x + directionX * distance, y + directionY * distance);
                    var blocking = _host.FirstOrDefault(bounds => box.Overlaps(bounds, (clearance - 1e-9) / 2.0));
                    if (blocking == null)
                    {
                        break;
                    }

                    distance += Math.Min(
                        GetDistanceToClear(directionX, box.MinX, box.MaxX, blocking.MinX - clearance, blocking.MaxX + clearance),
                        GetDistanceToClear(directionY, box.MinY, box.MaxY, blocking.MinY - clearance, blocking.MaxY + clearance));
                }

                return distance;
            }

            private static double GetDistanceToClear(double direction, double min, double max, double blockedMin, double blockedMax)
            {
                if (direction > 1e-6)
                {
                    return (blockedMax - min) / direction;
                }

                return direction < -1e-6 ? (max - blockedMin) / -direction : double.MaxValue;
            }

            private IEnumerable<ObstacleBounds> GetNearby(ObstacleBounds box)
            {
                var obstacles = _detector._spatialIndex.GetNearbyObstacles(box);
                _detector._spatialFilteredChecks += obstacles.Count;

                return obstacles
                    .Where(obstacle => IgnoredOwner == null || !Equals(obstacle.Owner, IgnoredOwner))
                    .Where(obstacle => box.Overlaps(obstacle, _detector._gapInFeet))
                    .Select(obstacle => obstacle.Visible)
                    .Where(obstacle => !IsSurroundingArea(obstacle))
                    .Concat(_detector._newTagsIndex.GetNearbyObstacles(box))
                    .Concat(_host);
            }

            /// <summary>
            /// The tagged element stands inside something larger than the whole search range, such as a coverage circle
            /// or a big platform. No position avoids it, so it must not count.
            /// </summary>
            private bool IsSurroundingArea(ObstacleBounds bounds)
            {
                return bounds.MaxX - bounds.MinX > _areaSize && bounds.MaxY - bounds.MinY > _areaSize &&
                       bounds.MinX < _anchorX && bounds.MaxX > _anchorX && bounds.MinY < _anchorY && bounds.MaxY > _anchorY;
            }
        }

        /// <summary>
        /// Get performance diagnostics
        /// </summary>
        public string GetPerformanceDiagnostics()
        {
            int totalObstacles = _obstacles.Count + _newlyCreatedTags.Count;
            return $"Collision checks: {_collisionChecksPerformed}, Spatial filtered: {_spatialFilteredChecks}, Total obstacles: {totalObstacles}";
        }

        public int GetNewTagCount()
        {
            return _newlyCreatedTags.Count;
        }

        public class ObstacleBounds
        {
            private ObstacleBounds _visible;

            /// <summary>The element these bounds belong to (see <see cref="TagTarget.Key"/>); null for tags.</summary>
            public (ElementId LinkId, ElementId ElementId)? Owner { get; set; }

            /// <summary>Measures the visible part of the obstacle; null when these bounds are all there is.</summary>
            public Func<ObstacleBounds> MeasureVisible { get; set; }

            /// <summary>What the view draws within these bounds, measured on first use.</summary>
            public ObstacleBounds Visible => _visible ?? (_visible = MeasureVisible?.Invoke() ?? this);

            public double MinX { get; }
            public double MaxX { get; }
            public double MinY { get; }
            public double MaxY { get; }

            public ObstacleBounds(double minX, double maxX, double minY, double maxY)
            {
                MinX = minX;
                MaxX = maxX;
                MinY = minY;
                MaxY = maxY;
            }

            public ObstacleBounds Offset(double x, double y)
            {
                return new ObstacleBounds(MinX + x, MaxX + x, MinY + y, MaxY + y);
            }

            /// <summary>The box around this one after scaling and rotating it about the origin.</summary>
            public ObstacleBounds Transform(double scale, double angle)
            {
                var cos = scale * Math.Cos(angle);
                var sin = scale * Math.Sin(angle);
                var xs = new[] { MinX * cos - MinY * sin, MinX * cos - MaxY * sin, MaxX * cos - MinY * sin, MaxX * cos - MaxY * sin };
                var ys = new[] { MinX * sin + MinY * cos, MinX * sin + MaxY * cos, MaxX * sin + MinY * cos, MaxX * sin + MaxY * cos };
                return new ObstacleBounds(xs.Min(), xs.Max(), ys.Min(), ys.Max());
            }

            /// <summary>The same box, enlarged to include a point.</summary>
            public ObstacleBounds Include(double x, double y)
            {
                return new ObstacleBounds(Math.Min(MinX, x), Math.Max(MaxX, x), Math.Min(MinY, y), Math.Max(MaxY, y));
            }

            /// <summary>
            /// Boxes along a straight element with these bounds and this location line. The element's thickness follows
            /// from how much larger the bounds are than the line.
            /// </summary>
            public List<ObstacleBounds> SplitAlong(double startX, double startY, double endX, double endY)
            {
                var lengthX = Math.Abs(endX - startX);
                var lengthY = Math.Abs(endY - startY);
                var length = Math.Sqrt(lengthX * lengthX + lengthY * lengthY);
                if (lengthX < 1.0 || lengthY < 1.0)
                {
                    return new List<ObstacleBounds> { this };
                }

                // For a line at angle a: width = lengthX + thickness * sin(a), height = lengthY + thickness * cos(a).
                // Both give the same thickness, except where joins extend the element; the smaller one is closer then.
                var thickness = Math.Max(0.0, Math.Min(
                    (MaxX - MinX - lengthX) * length / lengthY,
                    (MaxY - MinY - lengthY) * length / lengthX));
                var paddingX = thickness * lengthY / length / 2.0;
                var paddingY = thickness * lengthX / length / 2.0;

                // The location line of a wall can run along its face: use the middle of the bounds instead
                var shiftX = (MinX + MaxX - startX - endX) / 2.0;
                var shiftY = (MinY + MaxY - startY - endY) / 2.0;

                var count = (int)Math.Min(200, Math.Ceiling(length / Math.Max(1.0, thickness)));
                var boxes = new List<ObstacleBounds>(count);
                for (int i = 0; i < count; i++)
                {
                    var fromX = startX + (endX - startX) * i / count;
                    var fromY = startY + (endY - startY) * i / count;
                    var toX = startX + (endX - startX) * (i + 1) / count;
                    var toY = startY + (endY - startY) * (i + 1) / count;
                    boxes.Add(new ObstacleBounds(
                        Math.Min(fromX, toX) - paddingX,
                        Math.Max(fromX, toX) + paddingX,
                        Math.Min(fromY, toY) - paddingY,
                        Math.Max(fromY, toY) + paddingY).Offset(shiftX, shiftY));
                }

                return boxes;
            }

            public bool Overlaps(ObstacleBounds other, double gapInFeet)
            {
                if (other == null)
                {
                    return false;
                }

                // Check if two rectangles overlap (with gap buffer)
                return !(other.MaxX + gapInFeet < MinX - gapInFeet ||
                         other.MinX - gapInFeet > MaxX + gapInFeet ||
                         other.MaxY + gapInFeet < MinY - gapInFeet ||
                         other.MinY - gapInFeet > MaxY + gapInFeet);
            }
        }
    }
}
