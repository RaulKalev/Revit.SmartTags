using Autodesk.Revit.DB;
using SmartTags.Services;
using System;
using System.Collections.Generic;

namespace SmartTags.Models
{
    /// <summary>What placing an existing tag again did to it.</summary>
    public class TagAdjustmentProposal
    {
        public TagStateSnapshot OldState { get; }
        public TagStateSnapshot NewState { get; }

        /// <summary>False when no free position was found.</summary>
        public bool CollisionFree { get; }

        /// <summary>The room the tag takes up at its new place; null without collision avoidance.</summary>
        public TagCollisionDetector.ObstacleBounds Bounds { get; }

        public TagAdjustmentProposal(TagStateSnapshot oldState, TagStateSnapshot newState, TagLayoutResult result)
        {
            OldState = oldState;
            NewState = newState;
            CollisionFree = result.CollisionFree;
            Bounds = result.Bounds;
        }

        public bool IsSignificantChange(XYZ viewDirection)
        {
            return DescribeChanges(viewDirection).Length > 0;
        }

        /// <summary>What changed, for example "position, tag type"; empty when nothing did.</summary>
        /// <param name="viewDirection">Movement towards or away from the viewer does not show and does not count.</param>
        public string DescribeChanges(XYZ viewDirection, double toleranceFeet = 0.00164)
        {
            var changes = new List<string>();

            var movement = NewState.TagHeadPosition - OldState.TagHeadPosition;
            var inViewPlane = movement - viewDirection.Multiply(movement.DotProduct(viewDirection));
            if (inViewPlane.GetLength() > toleranceFeet)
            {
                changes.Add("position");
            }

            if (OldState.TagTypeId != NewState.TagTypeId)
            {
                changes.Add("tag type");
            }

            if (OldState.HasLeader != NewState.HasLeader || OldState.LeaderEndCondition != NewState.LeaderEndCondition)
            {
                changes.Add("leader");
            }

            // A full turn looks the same
            var turned = Math.Abs(Math.IEEERemainder(NewState.RotationAngle - OldState.RotationAngle, 2.0 * Math.PI)) > 0.001;
            if (OldState.Orientation != NewState.Orientation || turned)
            {
                changes.Add("rotation");
            }

            return string.Join(", ", changes);
        }
    }
}
