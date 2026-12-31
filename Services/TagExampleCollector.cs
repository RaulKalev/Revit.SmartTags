using Autodesk.Revit.DB;
using SmartTags.ExternalEvents;
using SmartTags.Models;
using System;
using System.Collections.Generic;
using System.Linq;

namespace SmartTags.Services
{
    /// <summary>Reads how the elements of a project are tagged. Nothing is changed, so no transaction is needed.</summary>
    public class TagExampleCollector
    {
        private readonly Document _doc;
        private readonly Dictionary<ElementId, string> _contents = new Dictionary<ElementId, string>();
        private readonly Dictionary<ElementId, ElementId> _oppositeTypes = new Dictionary<ElementId, ElementId>();

        private static readonly Dictionary<PlacementDirection, PlacementDirection> Opposites = new Dictionary<PlacementDirection, PlacementDirection>
        {
            { PlacementDirection.Left, PlacementDirection.Right },
            { PlacementDirection.Right, PlacementDirection.Left },
            { PlacementDirection.Up, PlacementDirection.Down },
            { PlacementDirection.Down, PlacementDirection.Up }
        };

        public TagExampleCollector(Document doc)
        {
            _doc = doc;
        }

        /// <summary>
        /// The element type of an example by category, family and type name, which stay the same across links and projects.
        /// </summary>
        public static string GetTypeKey(Element element)
        {
            var type = element.Document.GetElement(element.GetTypeId()) as ElementType;
            return $"{element.Category?.Id}|{type?.FamilyName}|{type?.Name ?? element.Name}";
        }

        /// <summary>All tagged elements, once for each view they are tagged in.</summary>
        public List<LearnedElement> Collect()
        {
            var tags = new FilteredElementCollector(_doc)
                .OfClass(typeof(IndependentTag))
                .Cast<IndependentTag>()
                .Where(IsUsable)
                .OrderBy(tag => tag.Id, Comparer<ElementId>.Create((a, b) => a.Compare(b)))
                .GroupBy(tag => (tag.OwnerViewId, TagTarget.GetTaggedKeys(tag).First()));

            return tags
                .Select(group => Read(group.Key.OwnerViewId, group.Key.Item2, group))
                .Where(element => element != null)
                .ToList();
        }

        private static bool IsUsable(IndependentTag tag)
        {
            try
            {
                // A tag for several elements has no place of its own next to one of them
                return !tag.IsOrphaned &&
                       !tag.IsMaterialTag &&
                       tag.MultiReferenceAnnotationId == ElementId.InvalidElementId &&
                       tag.GetTaggedElementIds().Count == 1;
            }
            catch (Exception)
            {
                return false;
            }
        }

        private LearnedElement Read(ElementId viewId, (ElementId LinkId, ElementId ElementId) key, IEnumerable<IndependentTag> tags)
        {
            try
            {
                var view = _doc.GetElement(viewId) as View;
                var target = TagTarget.FromKey(_doc, key);
                if (view == null || target?.Element.Category == null || !ElementPoseReader.TryGetPosition(target, view, out var position))
                {
                    return null;
                }

                return new LearnedElement
                {
                    CategoryId = target.Element.Category.Id,
                    IsLinked = target.IsLinked,
                    Example = new TagExample
                    {
                        ElementTypeKey = GetTypeKey(target.Element),
                        ViewId = viewId,
                        ViewTemplateId = view.ViewTemplateId,
                        ViewType = view.ViewType,
                        Pose = ElementPoseReader.GetPose(target, view),
                        Flags = ElementPoseReader.GetFlags(target.Element),
                        Tags = tags.Select(tag => Read(tag, view, position)).ToList()
                    }
                };
            }
            catch (Exception)
            {
                // One unreadable tag is no reason to learn nothing
                return null;
            }
        }

        private LearnedTag Read(IndependentTag tag, View view, XYZ position)
        {
            var result = new LearnedTag
            {
                TagTypeId = tag.GetTypeId(),
                OppositeTypeId = GetOppositeType(tag.GetTypeId()),
                Content = GetContent(tag.GetTypeId()),
                Head = ToPaper(tag.TagHeadPosition, view, position),
                Orientation = tag.TagOrientation,
                Angle = tag.TagOrientation == TagOrientation.AnyModelDirection ? tag.RotationAngle : 0.0,
                HasLeader = tag.HasLeader,
                HasText = TagLayoutService.HasText(tag)
            };

            if (result.HasLeader)
            {
                result.LeaderEndCondition = tag.LeaderEndCondition;
                var reference = tag.GetTaggedReferences().First();
                if (tag.HasLeaderElbow(reference))
                {
                    result.LeaderElbow = ToPaper(tag.GetLeaderElbow(reference), view, position);
                }

                if (result.LeaderEndCondition == LeaderEndCondition.Free)
                {
                    result.LeaderEnd = ToPaper(tag.GetLeaderEnd(reference), view, position);
                }
            }

            return result;
        }

        private string GetContent(ElementId tagTypeId)
        {
            if (!_contents.TryGetValue(tagTypeId, out var content))
            {
                var type = _doc.GetElement(tagTypeId) as ElementType;
                content = type?.FamilyName + "|" + DirectionWords.WithoutDirection(type?.Name);
                _contents[tagTypeId] = content;
            }

            return content;
        }

        private ElementId GetOppositeType(ElementId tagTypeId)
        {
            if (!_oppositeTypes.TryGetValue(tagTypeId, out var opposite))
            {
                opposite = FindOppositeType(_doc.GetElement(tagTypeId) as FamilySymbol);
                _oppositeTypes[tagTypeId] = opposite;
            }

            return opposite;
        }

        private ElementId FindOppositeType(FamilySymbol type)
        {
            var directions = Opposites.Where(pair => DirectionWords.Contains(type?.Name, pair.Key)).Select(pair => pair.Value).ToList();
            if (directions.Count != 1)
            {
                return null;
            }

            var name = DirectionWords.WithoutDirection(type.Name);
            return type.Family.GetFamilySymbolIds()
                .Select(id => _doc.GetElement(id))
                .FirstOrDefault(other =>
                    DirectionWords.WithoutDirection(other.Name) == name && DirectionWords.Contains(other.Name, directions[0]))
                ?.Id;
        }

        private static PaperPoint ToPaper(XYZ point, View view, XYZ position)
        {
            var offset = (point - position).Divide(Math.Max(1, view.Scale));
            return new PaperPoint(offset.DotProduct(view.RightDirection), offset.DotProduct(view.UpDirection));
        }
    }

    /// <summary>An example together with where its element comes from.</summary>
    public class LearnedElement
    {
        public ElementId CategoryId { get; set; }
        public bool IsLinked { get; set; }
        public TagExample Example { get; set; }
    }
}
