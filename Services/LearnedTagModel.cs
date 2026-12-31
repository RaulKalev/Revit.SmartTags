using Autodesk.Revit.DB;
using SmartTags.Models;
using System;
using System.Collections.Generic;
using System.Linq;

namespace SmartTags.Services
{
    /// <summary>
    /// What the tags of a project say about tagging in one view. Views with the same view template come first: they show the
    /// same system on other floors, where the same elements get the same tags.
    /// </summary>
    public class LearnedTagModel
    {
        private readonly Document _doc;
        private readonly ElementId _viewId;
        private readonly Dictionary<string, List<LearnedElement>> _examples;
        private readonly Dictionary<string, TagPattern> _patterns = new Dictionary<string, TagPattern>();

        // Element types and categories that are tagged in views like this one. Others belong to another kind of drawing.
        private readonly HashSet<string> _usualTypes;
        private readonly HashSet<ElementId> _usualCategories;

        private LearnedTagModel(Document doc, View view, List<LearnedElement> elements)
        {
            _doc = doc;
            _viewId = view.Id;
            Categories = elements
                .GroupBy(element => element.CategoryId)
                .Select(group => (group.Key, group.Any(element => element.IsLinked)))
                .ToList();

            // For each element type only the most similar views that have it
            _examples = elements
                .GroupBy(element => element.Example.ElementTypeKey)
                .ToDictionary(
                    group => group.Key,
                    group => group.GroupBy(element => GetDistance(element.Example, view)).OrderBy(level => level.Key).First().ToList());

            // Without a view template the few tags already in the view do not tell which other elements belong in it
            var hasSimilarViews = elements.Any(element => GetDistance(element.Example, view) == 0 &&
                (view.ViewTemplateId != ElementId.InvalidElementId || element.Example.ViewId != view.Id));
            var usual = _examples.Where(pair => !hasSimilarViews || GetDistance(pair.Value[0].Example, view) == 0).ToList();
            _usualTypes = new HashSet<string>(usual.Select(pair => pair.Key));
            _usualCategories = new HashSet<ElementId>(usual.Select(pair => pair.Value[0].CategoryId));
        }

        /// <summary>Categories with examples, and whether the examples include elements in links.</summary>
        public List<(ElementId CategoryId, bool IncludesLinks)> Categories { get; }

        public static LearnedTagModel Learn(Document doc, View view)
        {
            return new LearnedTagModel(doc, view, new TagExampleCollector(doc).Collect());
        }

        /// <summary>False when the project or the view has changed since the tags were read.</summary>
        public bool IsFor(Document doc, View view)
        {
            return _doc.IsValidObject && _doc.Equals(doc) && _viewId == view?.Id;
        }

        /// <summary>True when both were learned for the same view, before and after a change of its tags.</summary>
        public bool IsForSameView(LearnedTagModel other)
        {
            return other != null && _viewId == other._viewId && _doc.IsValidObject && _doc.Equals(other._doc);
        }

        public bool CanTag(Element element)
        {
            return element?.Category != null && _examples.ContainsKey(TagExampleCollector.GetTypeKey(element));
        }

        /// <summary>The pattern for an element type, or null when none of its elements is tagged.</summary>
        public TagPattern GetPattern(string typeKey)
        {
            if (!_patterns.TryGetValue(typeKey, out var pattern) && _examples.TryGetValue(typeKey, out var examples))
            {
                pattern = TagPattern.Learn(examples.Select(element => element.Example).ToList());
                _patterns[typeKey] = pattern;
            }

            return pattern;
        }

        /// <summary>The elements in the view that belong to a category with examples.</summary>
        public List<TagTarget> CollectTargets(Document doc, View view)
        {
            return Categories
                .SelectMany(category => TagTarget.CollectInView(doc, view, category.CategoryId, category.IncludesLinks))
                .Where(target => target.Element.Category != null)
                .ToList();
        }

        /// <summary>The element types in the view with what was learned about them.</summary>
        public LearnedTagOverview GetOverview(Document doc, View view)
        {
            var tagged = TagExistenceChecker.GetTaggedKeysInView(doc, view, ElementId.InvalidElementId);
            var overview = new LearnedTagOverview();
            foreach (var group in CollectTargets(doc, view).GroupBy(target => TagExampleCollector.GetTypeKey(target.Element)))
            {
                var element = group.First().Element;
                var type = element.Document.GetElement(element.GetTypeId()) as ElementType;
                var name = string.IsNullOrEmpty(type?.FamilyName) ? element.Name : $"{type.FamilyName} : {type.Name}";
                var pattern = GetPattern(group.Key);
                if (pattern == null)
                {
                    if (_usualCategories.Contains(element.Category.Id))
                    {
                        overview.TypesWithoutExample.Add(name);
                    }

                    continue;
                }

                overview.Types.Add(new LearnedTypeInfo
                {
                    TypeKey = group.Key,
                    Name = name,
                    TagNames = GetTagNames(pattern),
                    ExampleCount = pattern.ExampleCount,
                    PredictedCount = pattern.PredictedCount,
                    DecidingParameter = pattern.DecidingParameter,
                    ElementCount = group.Count(),
                    UntaggedCount = group.Count(target => !tagged.Contains(target.Key)),
                    IsUsual = _usualTypes.Contains(group.Key)
                });
            }

            overview.Types.Sort((a, b) => a.IsUsual != b.IsUsual
                ? b.IsUsual.CompareTo(a.IsUsual)
                : string.Compare(a.Name, b.Name, StringComparison.CurrentCulture));
            overview.TypesWithoutExample.Sort(StringComparer.CurrentCulture);
            return overview;
        }

        private string GetTagNames(TagPattern pattern)
        {
            var tags = pattern.Suggest(new ElementPose(0, false), null)[0].Tags;
            return string.Join(" + ", tags.Select(tag => _doc.GetElement(tag.TagTypeId)?.Name).Where(name => name != null));
        }

        private static int GetDistance(TagExample example, View view)
        {
            if (example.ViewId == view.Id ||
                (view.ViewTemplateId != ElementId.InvalidElementId && example.ViewTemplateId == view.ViewTemplateId))
            {
                return 0;
            }

            return example.ViewType == view.ViewType ? 1 : 2;
        }
    }

    public class LearnedTagOverview
    {
        public List<LearnedTypeInfo> Types { get; } = new List<LearnedTypeInfo>();
        public List<string> TypesWithoutExample { get; } = new List<string>();
    }

    public class LearnedTypeInfo
    {
        public string TypeKey { get; set; }
        public string Name { get; set; }
        public string TagNames { get; set; }
        public int ExampleCount { get; set; }
        public int PredictedCount { get; set; }
        public string DecidingParameter { get; set; }
        public int ElementCount { get; set; }
        public int UntaggedCount { get; set; }

        /// <summary>True when views like this one have this element type tagged.</summary>
        public bool IsUsual { get; set; }
    }
}
