namespace TomasAI.IFM.Application.Backtesting.Control;
internal static partial class BacktestingResidentDisplayProjection
{
 static string HandoffExplanation(string phase,string? reason)
 {
  // Explicit owner-authored sentences are authoritative; machine reasons receive a display-only explanation.
  if(reason is not null&&reason.Any(char.IsWhiteSpace))return reason;
  if(phase=="Pending")return "Observed an accepted asynchronous handoff; broker acceptance has not been observed. The financial owner must confirm the submission outcome.";
  return reason switch{
   "TradeSubmissionPending"=>"Observed an opening request already pending; another entry requires a flat position with no pending opening request.",
   "PositionAlreadyOpen"=>"Observed an open position; another entry requires the position to be flat.",
   "ClosingOrAdjustmentPending"=>"Observed a pending close or adjustment; another entry requires that operation to finish and the position to be flat.",
   "PositionAdmissionChanged"=>"Observed position admission change before this request acquired permission; the request was not queued. A new entry requires flat state with no pending operation.",
   "RecoveryPending"=>"Observed Recovery Pending admission; new entries require approved position reconciliation before normal admission resumes.",
   "FinancialOutcomeUnknown"=>"Observed an unresolved prior financial outcome; another entry requires the broker order and position outcome to be confirmed.",
   "AsyncFinancialOwnerUnavailable"=>"The asynchronous financial owner is unavailable; a submission requires an available financial owner. Broker acceptance has not been observed.",
   "FinancialStateUnavailable" or "UnavailableUnresolved" or "Uninitialized"=>"The cached financial position state is unavailable; entry requires confirmed flat state and normal financial admission.",
   "AdmissionCancelled"=>"The submission request was cancelled before admission; it was not queued for financial dispatch.",
   "MaterialOwnerStopping"=>"The financial owner is stopping; it did not admit this new submission request.",
   _=>"Observed financial handoff "+phase+" with reason "+(reason??"not captured")+"; broker acceptance has not been established."};
 }
 static string AcceptedExplanation(BacktestingResidentFinancialReceipt accepted,BacktestingResidentFinancialReceipt[] receipts)
 {
  var opening=receipts.FirstOrDefault(r=>r.OperationId==accepted.OperationId&&r.Effect is "OpeningOrderPending" or "OpeningOrderFilled");
  var quantity=opening?.SignedQuantity;
  var side=quantity is{} q?(q>0?"Buy ":"Sell ")+Math.Abs((long)q)+" contract(s)":"direction and quantity not captured";
  var at=accepted.OccurredAtUtc?.ToString("O",System.Globalization.CultureInfo.InvariantCulture)??"time not captured";
  return "Observed "+side+" accepted for dispatch as order "+accepted.BrokerOrderId+" at "+at+" (trade "+accepted.TradeId+"). Contract is not captured in this receipt; fills are reported separately.";
 }
}
