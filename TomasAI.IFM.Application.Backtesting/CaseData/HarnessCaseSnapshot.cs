using System.Security.Cryptography;

namespace TomasAI.IFM.Application.Backtesting.CaseData;

/// <summary>Owns the admitted bytes. Caller-owned arrays cannot change an admitted case or its identity.</summary>
public sealed class HarnessCaseSnapshot
{
    readonly byte[] bytes;
    public string Sha256 { get; }
    public HarnessCaseSnapshot(HarnessCase value)
    {
        bytes = HarnessCaseReader.Write(value);
        Sha256 = Convert.ToHexStringLower(SHA256.HashData(bytes));
    }
    public HarnessCase Read() => HarnessCaseReader.Read(bytes);
}
