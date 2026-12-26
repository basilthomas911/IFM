using System.Security.Cryptography;
using System.Text.Json;
using Ifm.SnapshotOpeningVerifier;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
namespace Ifm.SnapshotOpeningVerifier.UnitTests;
public sealed class CaseIdentityTests
{
 static (EsDailySnapshotCase Case,string Raw) Input(){var bytes=File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory,"case.json"));return(JsonSerializer.Deserialize<EsDailySnapshotCase>(bytes,EsDailySnapshotJson.CreateOptions())!,Convert.ToHexStringLower(SHA256.HashData(bytes)));}
 [Fact] public void GenuineRawAndLogicalHashesAreDistinctAndBothVerified(){var v=Input();Assert.NotEqual(v.Raw,v.Case.ContentHash);OpeningVerifier.RequireCaseIdentity(v.Case,v.Raw);}
 [Fact] public void LogicalCaseHashCannotBeUsedAsRawPinnedFileHash(){var v=Input();Assert.Throws<InvalidDataException>(()=>OpeningVerifier.RequireCaseIdentity(v.Case,v.Case.ContentHash));}
 [Fact] public void RawFileHashCannotBeUsedAsLogicalCanonicalHash(){var v=Input();Assert.Throws<InvalidDataException>(()=>OpeningVerifier.RequireCaseIdentity(v.Case with{ContentHash=v.Raw},v.Raw));}
 [Fact] public void CorrectDeclaredHashesDoNotAdmitAlteredLogicalCaseContent(){var v=Input();Assert.Throws<InvalidDataException>(()=>OpeningVerifier.RequireCaseIdentity(v.Case with{CaseId="DifferentCase"},v.Raw));}
}
