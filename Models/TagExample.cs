using Autodesk.Revit.DB;
using System;
using System.Collections.Generic;

namespace SmartTags.Models
{
    /// <summary>A position in the view plane relative to the tagged element, in feet on paper.</summary>
    public struct PaperPoint
    {
        public PaperPoint(double x, double y)
        {
            X = x;
            Y = y;
        }

        public double X { get; }
        public double Y { get; }

        public double DistanceTo(PaperPoint other)
        {
            return Math.Sqrt((X - other.X) * (X - other.X) + (Y - other.Y) * (Y - other.Y));
        }
    }

    /// <summary>How an element stands in the view: its angle to the view's right direction, and whether it is mirrored.</summary>
    public struct ElementPose
    {
        public ElementPose(double angle, bool isMirrored)
        {
            Angle = angle;
            IsMirrored = isMirrored;
        }

        public double Angle { get; }
        public bool IsMirrored { get; }

        /// <summary>From view directions to the element's own directions.</summary>
        public PaperPoint ToElement(PaperPoint point)
        {
            var x = point.X * Math.Cos(Angle) + point.Y * Math.Sin(Angle);
            var y = point.Y * Math.Cos(Angle) - point.X * Math.Sin(Angle);
            return new PaperPoint(x, IsMirrored ? -y : y);
        }

        /// <summary>From the element's own directions to view directions.</summary>
        public PaperPoint ToView(PaperPoint point)
        {
            var y = IsMirrored ? -point.Y : point.Y;
            return new PaperPoint(
                point.X * Math.Cos(Angle) - y * Math.Sin(Angle),
                point.X * Math.Sin(Angle) + y * Math.Cos(Angle));
        }

        public double ToElement(double angle)
        {
            return IsMirrored ? Angle - angle : angle - Angle;
        }

        public double ToView(double angle)
        {
            return IsMirrored ? Angle - angle : Angle + angle;
        }
    }

    /// <summary>One tag of an element: what it looks like and where it stands, in view directions.</summary>
    public sealed class LearnedTag
    {
        public ElementId TagTypeId { get; set; }

        /// <summary>The variant of the type for the other side ("Left" for "Right"), or null.</summary>
        public ElementId OppositeTypeId { get; set; }

        /// <summary>Family and type without direction words: "Lock, Left" and "Lock, Right" show the same content.</summary>
        public string Content { get; set; }

        public PaperPoint Head { get; set; }

        /// <summary>Where the head of the example was in its view; null in the example itself.</summary>
        public PaperPoint? SourceHead { get; set; }
        public TagOrientation Orientation { get; set; }

        /// <summary>Only used with the Model orientation; the others follow the view.</summary>
        public double Angle { get; set; }

        public bool HasLeader { get; set; }
        public LeaderEndCondition LeaderEndCondition { get; set; }
        public PaperPoint? LeaderElbow { get; set; }
        public PaperPoint? LeaderEnd { get; set; }

        /// <summary>For an example: the tag shows a text. For a suggestion: the tag never stands without one.</summary>
        public bool HasText { get; set; }
    }

    /// <summary>An element with all its tags in one view.</summary>
    public sealed class TagExample
    {
        public string ElementTypeKey { get; set; }
        public ElementId ViewId { get; set; }
        public ElementId ViewTemplateId { get; set; }
        public ViewType ViewType { get; set; }
        public ElementPose Pose { get; set; }

        /// <summary>The element's Yes/No parameters by name.</summary>
        public Dictionary<string, bool> Flags { get; set; }

        public List<LearnedTag> Tags { get; set; }
    }

    /// <summary>A way to tag an element, taken from examples that look the same.</summary>
    public sealed class TagArrangement
    {
        public List<LearnedTag> Tags { get; set; }

        /// <summary>The number of examples behind it.</summary>
        public int ExampleCount { get; set; }

        /// <summary>
        /// True when the examples stand at another angle, so that the tags could land on this element. A place taken from
        /// elements that stand the same way is good even where it touches the element.
        /// </summary>
        public bool IsFromOtherPose { get; set; }
    }
}
