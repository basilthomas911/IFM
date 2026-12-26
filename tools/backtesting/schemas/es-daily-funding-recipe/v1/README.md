# SP04 policy binding dispositions

## Completed cohort

`ES.Daily.CompletedFiveMinute.BoundedClockSkew.v1` is a snapshot-only interpretation of TIM-02. It retains the existing five-minute interval and one-second preceding-cohort boundary allowance, and consumes the actual published `FutureClockSkew` value. Actual receipt availability must be at or before the knowledge cut. Truthful calculation/publication timestamps may precede exchange bar end within that configured clock bound. No timestamp is changed, no future bar is treated as complete, and there is no naked `PublishedNs >= BarEndNs` requirement. The owning Regime/Market operator invokes the policy at the appropriate DC/current reference time; capture does not evaluate it.

## Rounding

`ES.Daily.OrderComposer.FloorTwice.v1` names the actual `OrderComposer` signed-debit operation order: floor using the tick at raw price; recalculate the tick at the first limit; floor again. Preparation exports actual published midpoint/adverse-move values and pins the actual composer assembly digest in `ES.Daily.ResolvedRoundingPolicy.v1`. The shared helper preserves signed-decimal behavior, including tier changes. No default composition profile is authored or substituted.

## Funding

The separate `EsDailyCandidateFundingRecipe` 1.0 schema represents the existing specified $25,000/$50,000 rule with candidate provenance, effectivity and explicit binding. See the packaged recipe README. It supplies no broker/grant authority and does not modify published margin rows. Candidate capital compatibility with actual financial admission remains SP07/SP12 work. Missing explicit recipe data stays unavailable.

The existing snapshot 1.0 fields already carry funding settings and immutable canonical extensions; these additions declare the known versioned policy metadata keys instead of consuming arbitrary unknown extensions. All metadata participates in the existing canonical snapshot hash. Schema/encoding incompatibility remains technical, not a No Trade decision.
