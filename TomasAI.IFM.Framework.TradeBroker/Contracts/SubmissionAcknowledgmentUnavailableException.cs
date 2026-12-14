namespace TomasAI.IFM.Framework.TradeBroker.Contracts;

/// <summary>No definitive broker result is known. Callers retain exposure and reconcile; never blindly retry.</summary>
public sealed class SubmissionAcknowledgmentUnavailableException(string message) : IOException(message);
