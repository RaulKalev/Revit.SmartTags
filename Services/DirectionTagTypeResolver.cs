using Autodesk.Revit.DB;
using SmartTags.ExternalEvents;
using System;
using System.Collections.Generic;
using System.Linq;

namespace SmartTags.Services
{
    public class DirectionTagTypeResolver
    {
        public string DirectionKeyword { get; set; }
        public ElementId LeftTagTypeId { get; set; }
        public ElementId RightTagTypeId { get; set; }
        public ElementId UpTagTypeId { get; set; }
        public ElementId DownTagTypeId { get; set; }
        public ElementId DefaultTagTypeId { get; set; }

        public DirectionTagTypeResolver()
        {
            LeftTagTypeId = ElementId.InvalidElementId;
            RightTagTypeId = ElementId.InvalidElementId;
            UpTagTypeId = ElementId.InvalidElementId;
            DownTagTypeId = ElementId.InvalidElementId;
            DefaultTagTypeId = ElementId.InvalidElementId;
        }

        public ElementId ResolveTagTypeForDirection(PlacementDirection direction)
        {
            ElementId resolvedId = ElementId.InvalidElementId;

            switch (direction)
            {
                case PlacementDirection.Left:
                    resolvedId = LeftTagTypeId;
                    break;
                case PlacementDirection.Right:
                    resolvedId = RightTagTypeId;
                    break;
                case PlacementDirection.Up:
                    resolvedId = UpTagTypeId;
                    break;
                case PlacementDirection.Down:
                    resolvedId = DownTagTypeId;
                    break;
            }

            if (resolvedId == null || resolvedId == ElementId.InvalidElementId)
            {
                return DefaultTagTypeId;
            }

            return resolvedId;
        }

        /// <summary>
        /// Finds the tag type to use for each placement direction among the types of a tag category.
        /// </summary>
        /// <param name="baseTagTypeId">The chosen tag type. Its own direction variants come before other types.</param>
        public static DirectionCheckResult CheckDirectionTagTypes(
            Document doc,
            ElementId tagCategoryId,
            string directionKeyword,
            ElementId baseTagTypeId = null)
        {
            var result = new DirectionCheckResult();

            if (doc == null || tagCategoryId == null || tagCategoryId == ElementId.InvalidElementId)
            {
                result.ErrorMessage = "Invalid document or tag category.";
                return result;
            }

            if (string.IsNullOrWhiteSpace(directionKeyword))
            {
                result.ErrorMessage = "Direction keyword cannot be empty.";
                return result;
            }

            var tagTypes = new FilteredElementCollector(doc)
                .OfClass(typeof(FamilySymbol))
                .Cast<FamilySymbol>()
                .Where(symbol => symbol.Category != null && symbol.Category.Id == tagCategoryId)
                .Select(symbol => new DirectionTagTypeCandidate(symbol.Id, symbol.Family?.Name, symbol.Name))
                .OrderBy(type => type.FamilyName, StringComparer.CurrentCulture)
                .ThenBy(type => type.TypeName, StringComparer.CurrentCulture)
                .ToList();

            return MatchDirectionTagTypes(tagTypes, directionKeyword, baseTagTypeId);
        }

        /// <summary>
        /// The chosen type's own variant comes first ("Lock, Left" for "Lock, Right" of the same family), then other
        /// types of its family. A family without direction types only gets those of other families that contain the
        /// keyword: anything else would replace the chosen type with an unrelated one. The keyword also narrows the choice
        /// within a family; there a keyword that fits no direction type is ignored.
        /// </summary>
        public static DirectionCheckResult MatchDirectionTagTypes(
            IList<DirectionTagTypeCandidate> tagTypes,
            string keyword,
            ElementId baseTagTypeId)
        {
            var directions = new[] { PlacementDirection.Left, PlacementDirection.Right, PlacementDirection.Up, PlacementDirection.Down };
            var candidates = tagTypes
                .Where(type => directions.Any(direction => DirectionWords.Contains(type.TypeName, direction, keyword)))
                .ToList();

            var baseType = tagTypes.FirstOrDefault(type => type.TypeId == baseTagTypeId);
            if (baseType != null)
            {
                var ownFamily = candidates.Where(type => type.FamilyName == baseType.FamilyName).ToList();
                candidates = ownFamily.Count > 0 ? ownFamily : candidates.Where(type => type.ContainsText(keyword)).ToList();
            }

            return new DirectionCheckResult
            {
                Success = true,
                LeftMatch = FindBestMatch(candidates, keyword, PlacementDirection.Left, baseType),
                RightMatch = FindBestMatch(candidates, keyword, PlacementDirection.Right, baseType),
                UpMatch = FindBestMatch(candidates, keyword, PlacementDirection.Up, baseType),
                DownMatch = FindBestMatch(candidates, keyword, PlacementDirection.Down, baseType)
            };
        }

        private static List<DirectionTagTypeCandidate> NarrowIfAny(
            List<DirectionTagTypeCandidate> candidates,
            Func<DirectionTagTypeCandidate, bool> condition)
        {
            var narrowed = candidates.Where(condition).ToList();
            return narrowed.Count > 0 ? narrowed : candidates;
        }

        private static TagTypeMatch FindBestMatch(
            List<DirectionTagTypeCandidate> candidates,
            string keyword,
            PlacementDirection direction,
            DirectionTagTypeCandidate baseType)
        {
            var match = new TagTypeMatch
            {
                Direction = direction.ToString(),
                Found = false
            };

            var ownVariant = baseType == null ? null : candidates.FirstOrDefault(type =>
                type.FamilyName == baseType.FamilyName &&
                DirectionWords.Contains(type.TypeName, direction, keyword) &&
                DirectionWords.WithoutDirection(type.TypeName) == DirectionWords.WithoutDirection(baseType.TypeName));

            var bestMatch = ownVariant ?? NarrowIfAny(candidates, type => type.ContainsText(keyword))
                .FirstOrDefault(type => DirectionWords.Contains(type.TypeName, direction, keyword));

            if (bestMatch != null)
            {
                match.Found = true;
                match.TypeId = bestMatch.TypeId;
                match.TypeName = $"{bestMatch.FamilyName} : {bestMatch.TypeName}";
            }

            return match;
        }
    }

    public class DirectionTagTypeCandidate
    {
        public DirectionTagTypeCandidate(ElementId typeId, string familyName, string typeName)
        {
            TypeId = typeId;
            FamilyName = familyName ?? string.Empty;
            TypeName = typeName ?? string.Empty;
        }

        public ElementId TypeId { get; }
        public string FamilyName { get; }
        public string TypeName { get; }

        public bool ContainsText(string text)
        {
            var trimmed = text?.Trim() ?? string.Empty;
            return FamilyName.IndexOf(trimmed, StringComparison.CurrentCultureIgnoreCase) >= 0 ||
                   TypeName.IndexOf(trimmed, StringComparison.CurrentCultureIgnoreCase) >= 0;
        }
    }

    public class DirectionCheckResult
    {
        public bool Success { get; set; }
        public string ErrorMessage { get; set; }
        public TagTypeMatch LeftMatch { get; set; }
        public TagTypeMatch RightMatch { get; set; }
        public TagTypeMatch UpMatch { get; set; }
        public TagTypeMatch DownMatch { get; set; }

        public string GetSummary()
        {
            if (!Success)
            {
                return ErrorMessage ?? "Check failed.";
            }

            var parts = new List<string>();

            AddMatchSummary(parts, LeftMatch);
            AddMatchSummary(parts, RightMatch);
            AddMatchSummary(parts, UpMatch);
            AddMatchSummary(parts, DownMatch);

            if (parts.Count == 0)
            {
                return "No matching tag types found for any direction.";
            }

            return string.Join("\n", parts);
        }

        private void AddMatchSummary(List<string> parts, TagTypeMatch match)
        {
            if (match == null)
            {
                return;
            }

            if (match.Found)
            {
                parts.Add($"{match.Direction}: {match.TypeName}");
            }
            else
            {
                parts.Add($"{match.Direction}: No matching tag type found");
            }
        }
    }

    public class TagTypeMatch
    {
        public string Direction { get; set; }
        public bool Found { get; set; }
        public ElementId TypeId { get; set; }
        public string TypeName { get; set; }
    }
}
