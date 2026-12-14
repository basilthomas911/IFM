using System;
using System.Collections.Generic;
using System.Text;

namespace TomasAI.IFM.Domain.Trade.Shared.ViewModels;

public record IronCondorForwardDeltaDataModel(
   double ForwardDeltaValue)
{
    public double Min => TomasAI.IFM.Shared.AlgoMath.DoubleRoundingCompatibility.RoundToEven(ForwardDeltaValue, 3);
    public double Value => TomasAI.IFM.Shared.AlgoMath.DoubleRoundingCompatibility.RoundToEven(ForwardDeltaValue + 0.004, 3);
    public double Max => TomasAI.IFM.Shared.AlgoMath.DoubleRoundingCompatibility.RoundToEven(ForwardDeltaValue + 0.008, 3);
}
