using System.Security.Cryptography;
using System.Text.Json;
using Ifm.SnapshotOpeningVerifier;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;

namespace Ifm.SnapshotOpeningVerifier.UnitTests;

public sealed class ReferenceCaseIdentityTests
{
    static (EsDailySnapshotCase Case, string Raw) Input()
    {
        var bytes=File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory,"case-reference-v11.json"));
        return (JsonSerializer.Deserialize<EsDailySnapshotCase>(bytes,EsDailySnapshotJson.CreateOptions())!,
            Convert.ToHexStringLower(SHA256.HashData(bytes)));
    }
    [Fact] public void NewCompiledProvenanceRevisionHasItsOwnExactRawAndLogicalIdentity()
    {var input=Input();OpeningVerifier.RequireCaseIdentity(input.Case,input.Raw);Assert.NotEqual(input.Raw,input.Case.ContentHash);}
    [Fact] public void NewRawIdentityCannotAdmitOldLogicalIdentity()
    {var input=Input();Assert.Throws<InvalidDataException>(()=>OpeningVerifier.RequireCaseIdentity(input.Case with{ContentHash="7ccf076197b878cb27d780135e423b9b4dfbfa5bf870f8844fc49c979d021c94"},input.Raw));}
    [Fact] public void OldRawIdentityCannotAdmitNewLogicalIdentity()
    {var input=Input();Assert.Throws<InvalidDataException>(()=>OpeningVerifier.RequireCaseIdentity(input.Case,"96a2f03ab7580b6890c2afec69b9fc770761fdeb7512cfed36ced2c5343319d7"));}
    [Fact] public void ExactNewDeclaredHashesStillRejectChangedLogicalContent()
    {var input=Input();Assert.Throws<InvalidDataException>(()=>OpeningVerifier.RequireCaseIdentity(input.Case with{CaseId="ChangedInputs"},input.Raw));}
    [Fact] public void ArbitraryRawHashIsRejectedEvenWithCorrectNewLogicalContent()
    {var input=Input();Assert.Throws<InvalidDataException>(()=>OpeningVerifier.RequireCaseIdentity(input.Case,new string('a',64)));}
}
