# Eight ES Daily lifecycles on the same V33 build

**Result: 8/8 new controlled financial lifecycles passed on 23 December 2026.** All eight used the same sealed V33 parent and child packages, reused prepared history, and began with fresh trading state. Previous individual passes were not counted. Development remained stopped; DR1/SB1 are unchanged.

## Actual results

Each case began with $100,000 cash, no orders, fills, open positions or pending obligations. Each traded one ES contract, paid $2 in total modeled fees, and ended flat at financial revision 10. These SyntheticControlled fixtures exercise application behavior; these amounts are not research backtest returns or portfolio performance.

| Strategy / case | Entry | Exit | Net PnL | Final cash | Actual assertions |
|---|---:|---:|---:|---:|---|
| Morning Bull / Profit | 6,002.25 | 6,027.25 | $1,248.00 | $101,248.00 | [Passed](D:/IFM/Backtesting/B3-Control/financial-lifecycle-1622a84a3fb2419c9f354605934e689d/independent-lifecycle-assertions.json) |
| Morning Bull / Loss | 6,002.25 | 5,992.25 | −$502.00 | $99,498.00 | [Passed](D:/IFM/Backtesting/B3-Control/financial-lifecycle-5fa71cce1bc94c90ae236c3e0c2f81a6/independent-lifecycle-assertions.json) |
| Morning Bear DD1750 / Profit | 5,992.50 | 5,984.50 | $398.00 | $100,398.00 | [Passed](D:/IFM/Backtesting/B3-Control/financial-lifecycle-269b46e7ef14432b9078e88d3d5f6fa5/independent-lifecycle-assertions.json) |
| Morning Bear DD1750 / Loss | 5,992.50 | 6,027.50 | −$1,752.00 | $98,248.00 | [Passed](D:/IFM/Backtesting/B3-Control/financial-lifecycle-02146c012d3f47d596a7741b1cca730d/independent-lifecycle-assertions.json) |
| Afternoon Bull Fade / Profit | 6,010.25 | 6,005.00 | $260.50 | $100,260.50 | [Passed](D:/IFM/Backtesting/B3-Control/financial-lifecycle-a620fd74544f43f3808ec6068fce0152/independent-lifecycle-assertions.json) |
| Afternoon Bull Fade / Loss | 6,010.25 | 6,020.25 | −$502.00 | $99,498.00 | [Passed](D:/IFM/Backtesting/B3-Control/financial-lifecycle-df75801561c14af98dad7889617e0c71/independent-lifecycle-assertions.json) |
| Afternoon Bear Extension / Profit | 5,969.75 | 5,962.25 | $373.00 | $100,373.00 | [Passed](D:/IFM/Backtesting/B3-Control/financial-lifecycle-8d9f24dcaf594004b518a5833c671df8/independent-lifecycle-assertions.json) |
| Afternoon Bear Extension / Loss | 5,969.75 | 5,984.75 | −$752.00 | $99,248.00 | [Passed](D:/IFM/Backtesting/B3-Control/financial-lifecycle-fe6152ff482a48cf9d86ccd78eb8fcc6/independent-lifecycle-assertions.json) |

## Same build and reused history

The aggregate independently rehashed the complete frozen parent/child file rosters. The V33 parent manifest SHA-256 remains `2ba5ca39bbc4490c8fcdec0411684e841b371ab6387ea32466b102f412af0ac8`; the child remains `ce718c3eff1d579118f0981d8ca41f67f51489bbcecdb2c6b4202ae64ea905a0`. No application code, package binaries, strategy inputs, original case or oracle economics were changed during this matrix. Case-specific launch wrappers and external economic assertions remained separate from the trading runtime.

All eight consumed the same pinned prepared input history: `Application.Nov4.Original133.v1`, 133 history rows, manifest SHA-256 `b6062fe13d1a8df630c7e549b1a10bc62915c1f6383e5ab0198485e7919befc4`. The original prepared owner, manifest, fixture, binding, source recipe, qualification and definition pins match across all cases. Prepared history was reused; the tests did not rebuild six months of history for each run.

Each case had a new isolated root, run, clock, source journal, native epoch, source session, financial owner, grant, ledger scope and ledger path. All 12 audited identity sets contain eight distinct values. The shared prepared inputs did not carry trading state between cases. Morning Bull retained its original $1,000 case risk cap; the other cases retained $2,500. The $50,000 allocation rule remained distinct from $26,001 broker funding.

## Financial durability and shutdown

Independent reviews verified the actual committed workflow decisions and normal single-actor/emulator open and close orders, executable quote fills, fees, final cash and flat balances. Across the eight cases there were 16 filled orders, 16 execution facts, 16 fee facts and 16 durable balanced posting batches. Every case had no pending orders, unconfirmed writes or unsettled callbacks, zero remaining reserves, released financial ownership and normal retirement.

For each case, the nine original financial evidence pins, complete PostgreSQL archive and complete archive decode passed. The isolated database/principal and NATS account were retired through the normal path. Parent, child and owned infrastructure joins passed; exact process instances were absent and private ports were free before starting the next case. Original files and archives remain preserved.

Source, trigger, quote, fill and stop-policy reviews were independent of the financial review. Stop-level tables are read-only reconstructions through the normal evaluator, not an additional persisted runtime trace. Actual fills and financial postings are preserved runtime evidence. Sixteen early broker-account admission denials remain in the original logs; later normal pre-entry account qualification succeeded in each run.

## Evidence and scope

- [Final independent aggregate](D:/IFM/Backtesting/B3-Control/v33-eight-case-matrix-control-v1/final-eight-case-aggregate-v1.json) — SHA-256 `d4c39f8a4ac1f4d0f10bf7f48d284c2cbdbbfef349a80f40fab6494fb2267b0e`; links every case, original input/oracle, preserved readback, source review, financial review, archive, normal retirement and OS receipt.
- [Financial review summary](D:/IFM/Backtesting/B3-Candidate-Components/v33-eight-case-financial-peer-v1/financial-review-summary-v1.md).
- [Final DR1/SB1 integrity verification](D:/IFM/Backtesting/B3-Control/v33-eight-case-matrix-control-v1/dr1-sb1-after.json) — all 40,797 pinned entries and eight configuration receipts unchanged; no application start or writes to originals. SHA-256 `2d706c5b0c4bc7881256e935bedf9743d9a72ce3fa5b3899d9fbd340f98fea9f`.
- [Matrix inputs and exact launch bindings](D:/IFM/Backtesting/B3-Candidate-Packages/b5-morning-bear-loss-v33/v33-eight-case-matrix-v1/matrix-manifest.json).

This completes the requested same-build eight-case normal financial lifecycle matrix. It does not establish crash/restart recovery, every wider SP13 qualification requirement, development deployment or production readiness. No further financial runs, development start, commit or push were performed. Overall accepted implementation work packages remain **13/20 (65%)**; this requested matrix is **8/8 (100%)**.
