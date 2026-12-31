using Autodesk.Revit.UI;
using SmartTags.Services;
using System;

namespace SmartTags.ExternalEvents
{
    /// <summary>Reads how the project is tagged and gives the window the elements of the active view with it.</summary>
    public class LearnTagsHandler : IExternalEventHandler
    {
        private readonly LearnedTagCache _learned;

        public LearnTagsHandler(LearnedTagCache learned)
        {
            _learned = learned;
        }

        /// <summary>Receives what was learned; null when no view is open that can hold tags.</summary>
        public Action<LearnedTagOverview> OnLearned { get; set; }
        public Action<string, bool> OnStatusMessage { get; set; }

        public void Execute(UIApplication app)
        {
            try
            {
                var doc = app.ActiveUIDocument?.Document;
                var view = doc?.ActiveView;
                OnLearned?.Invoke(view == null ? null : _learned.Get(doc, view).GetOverview(doc, view));
            }
            catch (Exception ex)
            {
                OnLearned?.Invoke(null);
                OnStatusMessage?.Invoke($"The tags of this project could not be read: {ex.Message}", true);
            }
        }

        public string GetName()
        {
            return "SmartTags Learn From Tags";
        }
    }
}
