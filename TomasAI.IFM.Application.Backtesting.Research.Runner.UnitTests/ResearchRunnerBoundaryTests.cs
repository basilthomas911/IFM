using System.Security.Cryptography;
using System.Text.Json;
using TomasAI.IFM.Application.Backtesting.Research;
using TomasAI.IFM.Application.Backtesting.Research.Runner;
using Xunit;

namespace TomasAI.IFM.Application.Backtesting.Research.Runner.UnitTests;

public sealed class ResearchRunnerBoundaryTests : IDisposable
{
    readonly string root = Path.Combine(Path.GetTempPath(), "ifm-research-" + Guid.NewGuid().ToString("N"));
    readonly DateOnly first = new(2024, 12, 2);
    public ResearchRunnerBoundaryTests() => Directory.CreateDirectory(root);
    ResearchConfiguration Configuration(byte[]? data = null)
    {
        var path = Path.Combine(root, "input.bin"); File.WriteAllBytes(path, data ?? []);
        var sessions = Enumerable.Range(5, 7).Select(m => new ResearchSession(new(2024, m, 1), true, ExpectedRows: 1))
            .Append(new(first, true, ExpectedRows: 1)).ToArray();
        return new()
        {
            StartDate = first, EndDateInclusive = first, CalibrationStartDate = new(2024, 5, 1),
            Files = [new(path, Convert.ToHexStringLower(SHA256.HashData(data ?? [])), "ES20241220", "EsTrades16.v1",
                sessions)], ExpectedSessions = sessions
        };
    }
    [Fact] public void Default_configuration_contains_no_application_connections()
    {
        var c = Configuration(); c.Validate();
        var json = JsonSerializer.Serialize(c, ResearchConfiguration.Json);
        Assert.DoesNotContain("password", json, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("postgres", json, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("nats", json, StringComparison.OrdinalIgnoreCase);
    }
    [Fact] public void Less_than_six_prior_calendar_months_is_rejected()
    {
        var c = Configuration() with { CalibrationStartDate = new(2024, 7, 1) };
        Assert.Throws<InvalidDataException>(c.Validate);
    }
    [Fact] public void Duplicate_session_cannot_double_count_portfolio_results()
    {
        var c = Configuration(); c = c with { Files = [c.Files[0], c.Files[0]] };
        Assert.Throws<InvalidDataException>(c.Validate);
    }
    [Theory]
    [InlineData("NQ20241220", "EsTrades16.v1")]
    [InlineData("ES20241220", "MBP10")]
    public void Unsupported_instruments_or_formats_fail_before_replay(string contract, string format)
    {
        var c = Configuration(); c = c with { Files = [c.Files[0] with { Contract = contract, Format = format }] };
        Assert.Throws<InvalidDataException>(c.Validate);
    }
    [Fact] public void Hash_failure_is_not_silent_substitution()
    {
        var c = Configuration([1]);
        Assert.Throws<InvalidDataException>(() => ResearchConfiguration.VerifyFile(c.Files[0].Path, new('a', 64)));
    }
    [Fact] public void Missing_eligible_scored_day_cannot_be_completed_with_zero_trades()
    {
        var c = Configuration(); ResearchSnapshot? last = null;
        var replay = new ResearchReplay(c, new(Guid.NewGuid(), 1, new('a', 64), new('b', 64), new('c', 64)), x => last = x, _ => { }, () => false);
        var error = Assert.Throws<InvalidDataException>(() => replay.Run());
        Assert.Contains("SCORED_SESSION_COVERAGE_MISSING", error.Message);
        Assert.Equal("Failed", last!.Status);
    }
    [Fact] public void Requested_stop_has_explicit_partial_status_and_no_fabricated_fills()
    {
        var c = Configuration(); var fills = new List<ResearchFill>();
        var replay = new ResearchReplay(c, new(Guid.NewGuid(), 1, new('a', 64), new('b', 64), new('c', 64)), _ => { }, fills.Add, () => true);
        var result = replay.Run();
        Assert.Equal("Stopped", result.Status); Assert.Empty(fills); Assert.Empty(result.Positions);
    }
    [Fact] public void Truncated_binary_record_fails_with_original_input_preserved()
    {
        var c = Configuration([1, 2, 3]);
        var replay = new ResearchReplay(c, new(Guid.NewGuid(), 1, new('a', 64), new('b', 64), new('c', 64)), _ => { }, _ => { }, () => false);
        Assert.Contains("TRUNCATED_RECORD", Assert.Throws<InvalidDataException>(() => replay.Run()).Message);
        Assert.Equal(new byte[] { 1, 2, 3 }, File.ReadAllBytes(c.Files[0].Path));
    }
    [Fact] public void Commission_schedule_is_historical_and_not_selected_from_future_date()
    {
        var c = Configuration() with { CommissionPerSideUsd = 2.25m, CommissionSchedule = [new(new(2026, 7, 1), 2.24m)] };
        Assert.Equal(2.25m, c.Commission(new(2026, 6, 30))); Assert.Equal(2.24m, c.Commission(new(2026, 7, 1)));
    }
    [Fact] public void Omitted_expected_calibration_day_is_rejected_before_reading_prices()
    {
        var c = Configuration(); c = c with { Files = [c.Files[0] with { Sessions = c.Files[0].Sessions.Skip(1).ToArray() }] };
        Assert.Contains("EXPECTED_CALENDAR_SOURCE_MISMATCH", Assert.Throws<InvalidDataException>(c.Validate).Message);
    }
    [Fact] public void Entire_missing_calibration_month_cannot_be_approved_as_six_months()
    {
        var c = Configuration(); var dates = c.ExpectedSessions.Where(s => s.Date.Month != 7).ToArray();
        c = c with { ExpectedSessions = dates, Files = [c.Files[0] with { Sessions = dates }] };
        Assert.Contains("CALENDAR_MONTH_COVERAGE_MISSING", Assert.Throws<InvalidDataException>(c.Validate).Message);
    }
    [Fact] public void Verified_reader_holds_the_hashed_bytes_and_rewinds_before_reading()
    {
        var c = Configuration([1, 2, 3]);
        using var source = ResearchConfiguration.OpenVerified(c.Files[0].Path, c.Files[0].Sha256);
        Assert.Equal(0, source.Position); Assert.Equal(1, source.ReadByte());
        Assert.Throws<IOException>(() => File.WriteAllBytes(c.Files[0].Path, [4, 5]));
    }
    public void Dispose()
    {
        var resolved = Path.GetFullPath(root);
        if (resolved.StartsWith(Path.GetFullPath(Path.GetTempPath()), StringComparison.OrdinalIgnoreCase)) Directory.Delete(resolved, true);
    }
}
