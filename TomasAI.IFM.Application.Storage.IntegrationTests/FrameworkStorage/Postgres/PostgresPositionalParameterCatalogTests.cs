using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using Npgsql;
using NpgsqlTypes;
using TomasAI.IFM.Application.Storage.EventSourceDb;
using TomasAI.IFM.Framework.Storage;
using TomasAI.IFM.Shared.Storage;
using TomasAI.IFM.Shared.EventSourcing.ViewModels;
using Xunit;

namespace TomasAI.IFM.Application.Storage.IntegrationTests.FrameworkStorage.Postgres;

public sealed class PostgresPositionalParameterCatalogTests
{
    static readonly Assembly StorageAssembly = typeof(EventSourceActorDbContext).Assembly;

    static readonly IReadOnlyDictionary<string, string> CqlAliases =
        new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["InsertActorCommandLog"] = "InsertCommandLog",
            ["GetCheckpointEventLogByIdentity"] = "GetEventLogFromCreationWithCheckpointIdentities",
            ["AggregateFindParameters"] = "ReadAggregateEventByCommand",
            ["AggregateWindowParameters"] = "ReadAggregateCheckpointWindow",
            ["ConcernWindowParameters"] = "ReadConcernCheckpointWindow",
            ["MaintenanceSourceStream"] = "HasCommittedMaintenanceStream",
            ["MaintenanceSourceStreams"] = "ReadMaintenanceSourceEvents",
            ["RetryEventProjectorExecution"] = "TryRetryEventProjectorExecution",
            ["SkipEventProjectorExecution"] = "TrySkipEventProjectorExecution",
            ["AppendFuturesItiInputs"] = "AppendFuturesItiJournalInputs",
            ["InvalidateFuturesItiSeals"] = "InvalidateFuturesItiEpochSeals",
            ["ReadFuturesItiSource"] = "ReadOriginalFuturesItiJournalInput",
            ["CheckpointFuturesItiInput"] = "UpsertFuturesItiInputCheckpoint",
            ["BindFuturesItiRoot"] = "BindFuturesItiJournalRoot",
            ["ReadFuturesItiBridge"] = "ReadFuturesItiEpochBridge",
            ["BridgeFuturesItiEpoch"] = "InsertFuturesItiEpochBridge",
            ["SealFuturesItiEpoch"] = "UpsertFuturesItiEpochSeal",
            ["ResidentFenceValues"] = "ResidentAcquireFence"
        };

    [Theory]
    [InlineData("EventSourceDb", "EventSourceActorDbSql")]
    [InlineData("SequenceIdDb", "SequenceIdDbSql")]
    public void EveryPostgresBinding_UsesTypedParametersInDollarOrdinalOrder(
        string catalogNamespace,
        string sqlTypeName)
    {
        var namespaceName = $"TomasAI.IFM.Application.Storage.{catalogNamespace}";
        var sqlType = StorageAssembly.GetType($"{namespaceName}.{sqlTypeName}", throwOnError: true)!;
        var bindTypes = StorageAssembly.GetTypes()
            .Where(type => type.Namespace == namespaceName && typeof(IBindValue).IsAssignableFrom(type))
            .OrderBy(type => type.Name)
            .ToArray();

        Assert.NotEmpty(bindTypes);
        Assert.Multiple(bindTypes.Select(bindType => (Action)(() => AssertBinding(bindType, sqlType))).ToArray());
    }

    [Fact]
    public void Aggregate_creation_lookup_binds_only_the_stream_when_command_is_absent()
    {
        var values = Assert.IsType<object?[]>(new AggregateFindParameters("aggregate/test", null).Bind());
        Assert.Equal(new object?[] { "aggregate/test" }, values);
        Assert.Contains("$1", EventSourceActorDbSql.ReadAggregateCreation, StringComparison.Ordinal);
        Assert.DoesNotContain("$2", EventSourceActorDbSql.ReadAggregateCreation, StringComparison.Ordinal);
    }

    static void AssertBinding(Type bindType, Type sqlType)
    {
        var sqlName = CqlAliases.GetValueOrDefault(bindType.Name, bindType.Name);
        var sqlField = sqlType.GetField(sqlName, BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static);
        Assert.True(sqlField is not null, $"No SQL field maps to {bindType.FullName}.");

        var sql = Assert.IsType<string>(sqlField!.GetValue(null));
        var ordinals = Regex.Matches(sql, @"\$(\d+)")
            .Select(match => int.Parse(match.Groups[1].Value))
            .ToArray();
        var expectedCount = ordinals.Length == 0 ? 0 : ordinals.Max();

        var constructor = bindType.GetConstructors().OrderByDescending(c => c.GetParameters().Count(p => p.ParameterType.IsArray)).First();
        var constructorParameters = constructor.GetParameters();
        var arguments = constructorParameters
            .Select((parameter, index) => CreateSentinel(parameter.ParameterType, index))
            .ToArray();
        var instance = Assert.IsAssignableFrom<IBindValue>(constructor.Invoke(arguments));
        var parameters = TomasAI.IFM.Framework.Storage.Postgres.PostgresValueBinding.CreateMany(Assert.IsType<object?[]>(instance.Bind()));
        var expectedParameters = constructorParameters
            .SelectMany((parameter, index) => ExpandExpectedParameters(parameter.ParameterType, arguments[index]))
            .ToArray();

        Assert.Equal(expectedCount, parameters.Length);
        Assert.Equal(expectedParameters.Length, parameters.Length);
        for (var index = 0; index < parameters.Length; index++)
        {
            var parameter = parameters[index];
            var expected = expectedParameters[index];
            Assert.Equal(string.Empty, parameter.ParameterName);
            if (expected.BoundType is { } boundType)
                Assert.Equal(boundType, parameter.NpgsqlDbType);
            else if (expected.ParameterType == typeof(DateTime))
                Assert.Contains(parameter.NpgsqlDbType, new[] { NpgsqlDbType.Timestamp, NpgsqlDbType.TimestampTz });
            else
                Assert.Equal(ExpectedDbType(expected.ParameterType), parameter.NpgsqlDbType);
            Assert.Equal(expected.Value, parameter.Value);

        }
    }

    static IEnumerable<ExpectedParameter> ExpandExpectedParameters(Type type, object value)
    {
        type = Nullable.GetUnderlyingType(type) ?? type;
        if (type == typeof(IReadOnlyList<FuturesItiJournalInput>))
        {
            var inputs = (IReadOnlyList<FuturesItiJournalInput>)value;
            yield return new(typeof(Guid[]), inputs.Select(input => input.CommandId).ToArray(), null);
            yield return new(typeof(string[]), inputs.Select(input => input.Stream).ToArray(), null);
            yield return new(typeof(string[]), inputs.Select(input => input.Dataset).ToArray(), null);
            yield return new(typeof(int[]), inputs.Select(input => input.PublisherId).ToArray(), null);
            yield return new(typeof(long[]), inputs.Select(input => input.InstrumentId).ToArray(), null);
            yield return new(typeof(Guid[]), inputs.Select(input => input.Epoch).ToArray(), null);
            yield return new(typeof(long[]), inputs.Select(input => input.Ordinal).ToArray(), null);
            yield return new(typeof(long[]), inputs.Select(input => input.MarketTicks).ToArray(), null);
            yield return new(typeof(byte[][]), inputs.Select(input => input.Payload).ToArray(), null);
            yield break;
        }
        if (!typeof(IBindValue).IsAssignableFrom(type))
        {
            yield return new ExpectedParameter(type, value, null);
            yield break;
        }

        foreach (var parameter in TomasAI.IFM.Framework.Storage.Postgres.PostgresValueBinding.CreateMany(Assert.IsType<object?[]>(((IBindValue)value).Bind())))
            yield return new ExpectedParameter(parameter.Value.GetType(), parameter.Value, parameter.NpgsqlDbType);
    }

    static object CreateSentinel(Type type, int index)
    {
        type = Nullable.GetUnderlyingType(type) ?? type;
        if (typeof(IBindValue).IsAssignableFrom(type))
        {
            var constructor = type.GetConstructors().OrderByDescending(c => c.GetParameters().Count(p => p.ParameterType.IsArray)).First();
            var arguments = constructor.GetParameters()
                .Select((parameter, nestedIndex) => CreateSentinel(parameter.ParameterType, index + nestedIndex))
                .ToArray();
            return constructor.Invoke(arguments);
        }

        var value = index + 1;
        if (type == typeof(IReadOnlyList<FuturesItiJournalInput>))
            return new FuturesItiJournalInput[] { new(new Guid(value, 0, 0, new byte[8]), "stream-2", "dataset-3", 4,
                5, new Guid(value + 5, 0, 0, new byte[8]), 7, 8, [9]) };
        if (type == typeof(string)) return $"value-{value}";
        if (type == typeof(int)) return value;
        if (type == typeof(long)) return (long)value;
        if (type == typeof(bool)) return index % 2 == 0;
        if (type == typeof(Guid)) return new Guid(value, 0, 0, new byte[8]);
        if (type == typeof(DateTime)) return new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc).AddMinutes(index);
        if (type == typeof(byte[])) return new byte[] { (byte)value };
        if (type == typeof(int[])) return new[] { value };
        if (type == typeof(string[])) return new[] { $"value-{value}" };
        if (type == typeof(Guid[])) return new[] { new Guid(value, 0, 0, new byte[8]) };
        if (type == typeof(long[])) return new[] { (long)value };
        if (type == typeof(byte[][])) return new[] { new byte[] { (byte)value } };
        throw new InvalidOperationException($"No PostgreSQL test sentinel exists for {type}.");
    }

    static NpgsqlDbType ExpectedDbType(Type type)
    {
        if (type == typeof(string)) return NpgsqlDbType.Text;
        if (type == typeof(int)) return NpgsqlDbType.Integer;
        if (type == typeof(long)) return NpgsqlDbType.Bigint;
        if (type == typeof(bool)) return NpgsqlDbType.Boolean;
        if (type == typeof(Guid)) return NpgsqlDbType.Uuid;
        if (type == typeof(DateTime)) return NpgsqlDbType.Timestamp;
        if (type == typeof(byte[])) return NpgsqlDbType.Bytea;
        if (type == typeof(int[])) return NpgsqlDbType.Array | NpgsqlDbType.Integer;
        if (type == typeof(string[])) return NpgsqlDbType.Array | NpgsqlDbType.Text;
        if (type == typeof(Guid[])) return NpgsqlDbType.Array | NpgsqlDbType.Uuid;
        if (type == typeof(long[])) return NpgsqlDbType.Array | NpgsqlDbType.Bigint;
        if (type == typeof(byte[][])) return NpgsqlDbType.Array | NpgsqlDbType.Bytea;
        throw new InvalidOperationException($"No PostgreSQL type expectation exists for {type}.");
    }

    readonly record struct ExpectedParameter(Type ParameterType, object Value, NpgsqlDbType? BoundType);
}
