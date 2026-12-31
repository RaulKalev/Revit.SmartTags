using Autodesk.Revit.DB;
using Autodesk.Revit.UI.Selection;
using System;

namespace SmartTags.Services
{
    /// <summary>
    /// Allows elements of one category, or by a condition. With links included, pick with <see cref="ObjectType.PointOnElement"/>: Revit
    /// then offers the link as the element and the element in it through the reference.
    /// </summary>
    public class CategorySelectionFilter : ISelectionFilter
    {
        private readonly Func<Element, bool> _isAllowed;
        private readonly Document _linkHostDocument;

        /// <param name="linkHostDocument">The document that holds the links, or null to allow host elements only.</param>
        public CategorySelectionFilter(ElementId categoryId, Document linkHostDocument = null)
            : this(element => element.Category != null && element.Category.Id == categoryId, linkHostDocument)
        {
        }

        public CategorySelectionFilter(Func<Element, bool> isAllowed, Document linkHostDocument = null)
        {
            _isAllowed = isAllowed;
            _linkHostDocument = linkHostDocument;
        }

        public bool AllowElement(Element elem)
        {
            if (_linkHostDocument != null && elem is RevitLinkInstance)
            {
                return true;
            }

            return IsAllowed(elem);
        }

        public bool AllowReference(Reference reference, XYZ position)
        {
            if (_linkHostDocument == null)
            {
                return false;
            }

            return IsAllowed(TagTarget.FromReference(_linkHostDocument, reference)?.Element);
        }

        private bool IsAllowed(Element element)
        {
            return element != null && _isAllowed(element);
        }
    }
}
