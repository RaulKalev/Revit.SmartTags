using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using System;
using System.Collections.Generic;

namespace SmartTags.ExternalEvents
{
    public class RetagApplyHandler : RetagHandlerBase
    {
        protected override void Adjust(UIDocument uiDoc, View view, List<IndependentTag> tags, RetagResult result)
        {
            var doc = uiDoc.Document;
            using (var transaction = new Transaction(doc, "SmartTags: " + OperationName))
            {
                transaction.Start();

                var collisionDetector = AdjustmentService.CreateCollisionDetector(doc, view, tags);
                foreach (var tag in tags)
                {
                    try
                    {
                        var proposal = AdjustmentService.Adjust(doc, view, tag, collisionDetector);
                        collisionDetector?.AddNewTag(proposal.Bounds);
                        result.AdjustedCount += proposal.IsSignificantChange(view.ViewDirection) ? 1 : 0;
                        result.CollisionCount += proposal.CollisionFree ? 0 : 1;
                    }
                    catch (Exception ex)
                    {
                        collisionDetector?.AddNewTag(collisionDetector.GetTagBounds(tag));
                        result.AddFailure(ex.Message);
                    }
                }

                if (transaction.Commit() != TransactionStatus.Committed)
                {
                    result.ErrorMessage = "Revit did not accept the changes. Nothing was changed.";
                }
            }
        }

        public override string GetName()
        {
            return "SmartTags Retag Apply";
        }
    }
}
