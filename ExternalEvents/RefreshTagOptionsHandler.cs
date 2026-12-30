using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using System;

namespace SmartTags.ExternalEvents
{
    /// <summary>Gives the window the active document when Revit is ready for it, to bring its lists up to date.</summary>
    public class RefreshTagOptionsHandler : IExternalEventHandler
    {
        public Action<Document> OnRefresh { get; set; }

        public void Execute(UIApplication app)
        {
            OnRefresh?.Invoke(app.ActiveUIDocument?.Document);
        }

        public string GetName()
        {
            return "SmartTags Refresh Tag Options";
        }
    }
}
