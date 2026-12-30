using Autodesk.Revit.DB;
using SmartTags.ExternalEvents;

namespace SmartTags.Services
{
    /// <summary>
    /// The settings that decide how a tag looks and where it goes. Tag all, Tag selected, Select and Retag share them.
    /// </summary>
    public class TagLayoutSettings
    {
        public ElementId TagTypeId { get; set; } = ElementId.InvalidElementId;
        public ElementId TagCategoryId { get; set; } = ElementId.InvalidElementId;
        public DirectionTagTypeResolver DirectionResolver { get; set; }
        public PlacementDirection Direction { get; set; } = PlacementDirection.Right;
        public bool DetectElementRotation { get; set; }
        public AnchorPoint AnchorPoint { get; set; } = AnchorPoint.Center;
        public bool HasLeader { get; set; }
        public double AttachedLength { get; set; }
        public double FreeLength { get; set; }
        public LeaderEndCondition LeaderEndCondition { get; set; } = LeaderEndCondition.Attached;
        public TagOrientation Orientation { get; set; } = TagOrientation.Horizontal;
        public double Angle { get; set; }
        public double MinimumOffsetMillimeters { get; set; } = 300.0;
        public bool EnableCollisionDetection { get; set; }
        public double CollisionGapMillimeters { get; set; } = 1.0;

        /// <summary>The tag type for the placement direction; the chosen tag type when that direction has none.</summary>
        public ElementId ResolveTagType()
        {
            return TagTypeOrientationResolver.ResolveTagType(TagTypeId, DirectionResolver, Direction);
        }
    }
}
