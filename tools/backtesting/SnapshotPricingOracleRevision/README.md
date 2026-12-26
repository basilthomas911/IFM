# Signed-price oracle revision

The original short-order expectations used the positive bid. That was an oracle authoring error. The preserved normal composer calculates signed debit first, applies `decimal.Floor` twice at the declared tick, then converts signed debit to positive broker leg price. This differs from flooring the positive bid or absolute raw debit.

`author.py` reads only the sealed case JSON, old expectations and baseline rule sources. It derives direction from captured catalog bias and reads bid, ask, increment and fraction from each prepared target snapshot. Exact `Fraction` arithmetic and an independent high-precision `Decimal(ROUND_FLOOR)` calculation must agree. No actual runtime records or outputs are read.

All fifteen expectation files are audited. Six contain prepared requests: the long Morning Bull price remains unchanged; five short prices change. No input case is copied or changed, and no stage decision, claim, group, quantity, direction or outcome changes. The opening financial oracle remains byte-identical.

`ContractProbe` subsequently checks the already authored expected arithmetic against the actual frozen v11 shared pricing helper. Its negative-price, exact-grid, changing-tick callback and invalid-increment guards protect the preserved rounding contract; this is not a strategy evaluation.

New per-family override receipts must bind the original source receipt and original expectation index, the unchanged case SHA, the old expectation SHA, the revised expectation and the exact permitted changed paths. Consumers must opt in to the new override. The original sealed case and expectation receipts remain historical evidence, never overwritten or silently reinterpreted.
