using System.Buffers;
using MessagePack;
using TomasAI.IFM.Domain.Portfolio.Shared.Financial;
using TomasAI.IFM.Domain.Portfolio.Shared.OrderComposition;
using TomasAI.IFM.Framework.Serialization;

/// <summary>Cross-language fixtures freeze the actual C# wire and canonical hashes for fund assignment.</summary>
internal static class AssignedFundFixtures
{
    public static void Export(string directory)
    {
        Directory.CreateDirectory(directory);
        foreach (int? fund in new int?[] { null, 703, 704 })
        {
            var request = new EvaluatePortfolioOrderCompositionCommand
            {
                PortfolioId = 101, OperationId = Guid.Parse("33333333-3333-3333-3333-333333333333"),
                RequestedAtUtc = new(2026, 11, 27, 14, 0, 0, DateTimeKind.Utc),
                ExpiresAtUtc = new(2026, 11, 27, 14, 5, 0, DateTimeKind.Utc),
                Access = new("assigned-fund-fixture", ["OrderCompositionEvaluate"]),
                Body = new()
                {
                    CompositionId = Guid.Parse("11111111-1111-1111-1111-111111111111"),
                    WorkflowId = Guid.Parse("22222222-2222-2222-2222-222222222222"),
                    DecisionHorizon = "Monthly", ValueDate = new(2026, 11, 27), Origin = "DesktopTradeOrder",
                    StrategyKind = PortfolioExecutionStrategyKind.FuturesOutright, PositionType = PortfolioExecutionPositionType.Opening,
                    ValidUntilUtc = new(2026, 11, 27, 14, 5, 0, DateTimeKind.Utc),
                    SetupTrade = new() { FundId = 703, OrderId = 4401, TradeId = 4701 }, AssignedFundId = fund
                }
            };
            request = request with { InputSha256 = FinancialCanonicalHash.Request(request) };
            var bytes = MessagePackSerializer.Serialize(request, MessagePackBinarySerializer.ContentOptions);
            File.WriteAllBytes(Path.Combine(directory, $"assigned-fund-{fund?.ToString() ?? "null"}.msgpack"), bytes);
            if (fund is null)
            {
                var policy = Guid.Parse("aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa");
                var stop = new PortfolioFuturesStopRisk(PortfolioFuturesStopRisk.Version, 15.25m, 50m,
                    5.20m, 12.50m, 0m, policy, 2, new string('a',64));
                var funding = new PortfolioFuturesFunding(PortfolioFuturesFunding.Version,1,0m,24000m,24000m,2.60m,3000m,
                    policy,2,new string('a',64),new string('b',64),"IFM-EMULATOR-PAPER",new()
                    { EvidenceId=policy,Version=1,ContentHash=new string('c',64),Source="IBKR-Emulator/GrossContractMargin/v1",
                      Environment="Emulator",ObservedAtUtc=request.RequestedAtUtc,ValidUntilUtc=request.ExpiresAtUtc },"").Seal();
                foreach (var (name,risk,capital) in new (string,PortfolioFuturesStopRisk,PortfolioFuturesFunding?)[] {
                    ("risk",stop,null),("funding",stop,funding),
                    ("invalid-risk",stop with{PolicyHash=new string('A',64)},null),
                    ("fractional-risk",stop with{InitialTrailingStopDistance=.25m,RoundTripCommissionUsd=.0000000000000000000000000001m,ExecutionAllowanceUsd=0m},null),
                    ("large-risk",stop with{InitialTrailingStopDistance=1000000.25m,RoundTripCommissionUsd=.0000000000000000000000000001m},null) })
                {
                    var current=request with{Body=request.Body with{FuturesStopRisk=risk,FuturesFunding=capital}};
                    current=current with{InputSha256=FinancialCanonicalHash.Request(current)};
                    File.WriteAllBytes(Path.Combine(directory,$"assigned-fund-{name}.msgpack"),MessagePackSerializer.Serialize(current,MessagePackBinarySerializer.ContentOptions));
                }
                var buffer = new ArrayBufferWriter<byte>();
                var writer = new MessagePackWriter(buffer);
                var reader = new MessagePackReader(bytes);
                var count = reader.ReadArrayHeader(); writer.WriteArrayHeader(count);
                for (var index = 0; index < count; index++)
                {
                    if (index != 14) { writer.WriteRaw(reader.ReadRaw()); continue; }
                    if (reader.ReadArrayHeader() != 36) throw new InvalidDataException("Candidate schema changed");
                    writer.WriteArrayHeader(35);
                    for (var slot = 0; slot < 35; slot++) writer.WriteRaw(reader.ReadRaw());
                    reader.Skip();
                }
                writer.Flush();
                var legacy = buffer.WrittenSpan.ToArray();
                var restored = MessagePackBinarySerializer.Shared.Deserialize<EvaluatePortfolioOrderCompositionCommand>(legacy)!;
                if (restored.Body.AssignedFundId is not null || FinancialCanonicalHash.Request(restored) != request.InputSha256)
                    throw new InvalidDataException("Legacy assignment changes canonical intent");
                File.WriteAllBytes(Path.Combine(directory, "assigned-fund-legacy.msgpack"), legacy);
            }
        }
    }
}
