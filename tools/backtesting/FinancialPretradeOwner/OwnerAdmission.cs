using Ifm.FinancialPretradeInfrastructure;
using TomasAI.IFM.Application.Backtesting.WorkerProtocol.V2;
namespace Ifm.FinancialPretradeOwner;
public sealed record FinancialPretradeOwnerAdmission(int Version,string Contract,WorkerPinnedFile OwnerPackage,WorkerPinnedFile ChildPackage,WorkerPinnedFile Profile,WorkerPinnedFile Case,WorkerPinnedFile EffectPolicy,WorkerPinnedFile Clock,WorkerPinnedFile AdministrativeResources,WorkerPinnedFile StaticInputs,FinancialPretradeInfrastructurePins Infrastructure)
{public string NatsUrl{get;init;}="nats://127.0.0.1:14222";}
