using Autodesk.Revit.DB;

namespace SmartTags.Models
{
    /// <summary>What a tag looks like at one moment, to tell whether placing it again changed anything.</summary>
    public class TagStateSnapshot
    {
        public XYZ TagHeadPosition { get; }
        public ElementId TagTypeId { get; }
        public bool HasLeader { get; }
        public LeaderEndCondition? LeaderEndCondition { get; }
        public TagOrientation Orientation { get; }
        public double RotationAngle { get; }

        public TagStateSnapshot(IndependentTag tag)
        {
            TagHeadPosition = tag.TagHeadPosition;
            TagTypeId = tag.GetTypeId();
            HasLeader = tag.HasLeader;
            Orientation = tag.TagOrientation;
            RotationAngle = tag.RotationAngle;

            if (HasLeader)
            {
                try
                {
                    LeaderEndCondition = tag.LeaderEndCondition;
                }
                catch (Autodesk.Revit.Exceptions.ApplicationException)
                {
                    // Not available for this tag
                }
            }
        }
    }
}
