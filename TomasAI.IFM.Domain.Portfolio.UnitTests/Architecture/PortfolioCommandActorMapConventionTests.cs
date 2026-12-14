using System.Collections;
using System.Reflection;
using FluentAssertions;
using MessagePack;
using TomasAI.IFM.Domain.Portfolio.CapacityReservation.Command.Actor;
using TomasAI.IFM.Domain.Portfolio.CapacityReservation.Emulator.Command.Actor;
using TomasAI.IFM.Domain.Portfolio.Command.Actor;
using TomasAI.IFM.Domain.Portfolio.Fund.Command.Actor;
using TomasAI.IFM.Domain.Portfolio.FinancialPolicy.Command.Actor;
using TomasAI.IFM.Domain.Portfolio.GeneralLedger.Command.Actor;
using TomasAI.IFM.Domain.Portfolio.Shared.Commands;
using TomasAI.IFM.Domain.Portfolio.Shared.Financial;
using TomasAI.IFM.Domain.Portfolio.Shared.Identities;
using TomasAI.IFM.Domain.Portfolio.Execution.EsDaily.Command.Actor;
using TomasAI.IFM.Domain.Portfolio.Shared.Execution.EsDaily;
using TomasAI.IFM.Shared.Validation;

namespace TomasAI.IFM.Domain.Portfolio.UnitTests.Architecture;

public sealed class PortfolioCommandActorMapConventionTests
{
    public static TheoryData<Type, string[]> Actors => new()
    {
        { typeof(TomasAI.IFM.Domain.Portfolio.Execution.EsDaily.Grant.Command.Actor.EsDailyStandingGrantCommandActor),
            [IssueEsDailyStandingGrantCommand.Verb, RetireEsDailyStandingGrantCommand.Verb] },
        { typeof(EsDailyTradeExecutionCommandActor), [PrepareEsDailyExecutionGrantCommand.Verb, ArmEsDailyExecutionCommand.Verb,
            SubmitEsDailyOpeningCommand.Verb, SubmitEsDailyClosingCommand.Verb,
            RecordEsDailySubmissionOutcomeCommand.Verb, AbortEsDailySubmissionCommand.Verb,
            AdoptEsDailyExposureEvidenceCommand.Verb, AdoptEsDailySubmissionRecoveryCommand.Verb, DisarmEsDailyExecutionCommand.Verb] },
        {
            typeof(PortfolioCommandActor),
            [
                CreatePortfolioCommand.Verb,
                AddPortfolioVersionCommand.Verb,
                ChangePortfolioOperatingStateCommand.Verb,
                AddFundToPortfolioCommand.Verb,
                DelegateFundAllocationCommand.Verb,
                DelegateFundRiskEnvelopeCommand.Verb,
                RetirePortfolioCommand.Verb,
                DeleteDraftPortfolioCommand.Verb,
            ]
        },
        {
            typeof(PortfolioFinancialPolicyCommandActor),
            [
                CreatePortfolioFinancialPolicyCommand.Verb,
                AddPortfolioFinancialPolicyVersionCommand.Verb,
                ActivateAndAssignPortfolioFinancialPolicyCommand.Verb,
                RetirePortfolioFinancialPolicyCommand.Verb,
                DeleteDraftPortfolioFinancialPolicyCommand.Verb,
            ]
        },
        {
            typeof(PortfolioFundCommandActor),
            [
                CreateFundMandateCommand.Verb,
                AddFundMandateVersionCommand.Verb,
                ConfigureFundBaseContractsCommand.Verb,
                ChangeFundOperatingStateCommand.Verb,
                AssignTradeTemplateCommand.Verb,
                ReserveFundOrderCompositionCommand.Verb,
                RegisterStrategyFundOrderCommand.Verb,
                ReleaseExpiredStrategyFundOrderCommand.Verb,
                CreateManualFundOrderCommand.Verb,
                AddManualFundOrderTradeCommand.Verb,
                ChangeManualFundOrderTradeCommand.Verb,
                RemoveManualFundOrderTradeCommand.Verb,
                RecordFundTradeSubmissionCommand.Verb,
                RecordFundTradeOpeningCommand.Verb,
                RecordFundTradeClosingCommand.Verb,
                ReleaseFundTradeSubmissionCommand.Verb,

                DeleteManualFundOrderCommand.Verb,
                MarkFundOrderComposingCommand.Verb,
                RecordFundOrderComposedCommand.Verb,
                RecordFundOrderRiskOutcomeCommand.Verb,
                AuthorizeFundOrderRiskCommand.Verb,
                SynchronizeFundRiskOutcomeCommand.Verb,
                CancelFundOrderCompositionCommand.Verb,
                ExpireFundOrderCompositionCommand.Verb,
            ]
        },
        { typeof(CapacityReservationCommandActor), [ChangeCapacityReservationCommand.Verb] },
        { typeof(EmulatorExecutionCommandActor), [SubmitEmulatorOrderCommand.Verb] },
        { typeof(LedgerConfigurationCommandActor), [ConfigureLedgerCommand.Verb] },
        { typeof(GeneralLedgerCommandActor), [PostFundTransactionCommand.Verb, PostFundTransactionsCommand.Verb] },
    };

    [Theory]
    [MemberData(nameof(Actors))]
    public void Parse_validation_and_receive_maps_expose_the_same_complete_command_set(
        Type actorType,
        string[] expectedVerbs)
    {
        var parseMap = GetMap(actorType, "_parseMap");
        var validationMap = GetMap(actorType, "_validationMap");
        var receiveMap = GetMap(actorType, "_receiveMap");

        parseMap.Keys.Cast<string>().Should().BeEquivalentTo(expectedVerbs);
        validationMap.Count.Should().Be(parseMap.Count);
        receiveMap.Keys.Cast<Type>().Should().BeEquivalentTo(validationMap.Keys.Cast<Type>());
    }

    [Theory]
    [MemberData(nameof(Actors))]
    public void Every_mapped_validator_accumulates_default_command_errors_without_throwing(
        Type actorType,
        string[] _)
    {
        var validationMap = GetMap(actorType, "_validationMap");

        foreach (DictionaryEntry entry in validationMap)
        {
            var command = Activator.CreateInstance((Type)entry.Key)!;
            var errors = ((Delegate)entry.Value).DynamicInvoke(command).Should().BeAssignableTo<List<ValidationError>>().Subject;

            errors.Should().Contain(error => error.ErrorMessage.Contains("CommandId", StringComparison.Ordinal));
            errors.Should().Contain(error => error.ErrorMessage.Contains("EntityId", StringComparison.Ordinal));
        }
    }

    [Fact]
    public void Cancel_and_expire_use_distinct_exact_command_types()
    {
        typeof(CancelFundOrderCompositionCommand)
            .Should().NotBe(typeof(ExpireFundOrderCompositionCommand));
    }

    [Fact]
    public void Cancel_and_expire_payloads_preserve_the_same_wire_shape()
    {
        var orderId = new PortfolioFundOrderId(1, 2, 3);
        var cancel = new CancelFundOrderCompositionCommand(orderId, 4, "reason");
        var expire = new ExpireFundOrderCompositionCommand(orderId, 4, "reason");

        MessagePackSerializer.Serialize(cancel)
            .Should().Equal(MessagePackSerializer.Serialize(expire));
    }

    static IDictionary GetMap(Type actorType, string fieldName)
    {
        var field = actorType.GetField(
            fieldName,
            BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.DeclaredOnly);

        field.Should().NotBeNull($"{actorType.Name} must declare {fieldName}");
        return field!.GetValue(null).Should().BeAssignableTo<IDictionary>().Subject;
    }
}
