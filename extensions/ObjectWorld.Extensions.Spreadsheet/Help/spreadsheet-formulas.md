---
id: objectworld.spreadsheet/formulas
keywords: spreadsheet, formula, function, name, reference, recalculation
order: 25
---
# Formulas

Type `=` and a formula in a cell. Formulas use numbers, text in quotes, `TRUE`/`FALSE`, cell references (`A1`, `$A$1`, `A:A`, `3:3`), ranges (`A1:B5`), other sheets (`Sheet2!A1`, `'My sheet'!A1`) and defined names. Operators, from tightest: `-` (sign), `%`, `^`, `* /`, `+ -`, `&` (join text), comparisons (`= <> < <= > >=`). A formula that can't be read stays open in the edit box and says where the problem is.

- **58 functions**: maths (`SUM`, `ROUND`, `MOD`…), logic (`IF`, `AND`, `IFERROR`…), `SUMIF`/`COUNTIF`/`AVERAGEIF` (with `>5`, `<>x`, `a*`), text, dates (`TODAY`, `DATE`, `EDATE`…) and lookup (`VLOOKUP`, `INDEX`, `MATCH`…). While you type a name, the line under the toolbar lists matching functions, and inside brackets it shows the signature with the argument you are on marked ▸.
- **Errors** are values: `#DIV/0!`, `#VALUE!`, `#REF!`, `#NAME?`, `#N/A`, `#NUM!`, `#CIRCULAR!`. They flow through formulas; hover over one for the reason.
- **Recalculation** is automatic and only touches cells that depend on what changed. `TODAY`, `NOW` and `RAND` recalculate on every change. A chain of more than 10,000 formulas on each other gives `#NUM!`.
- **References move** when you copy, fill, cut, insert or delete rows and columns, sort and rename sheets. `$` keeps a part fixed. **F4** while editing cycles `A1`, `$A$1`, `A$1`, `$A1`. Clicking a cell or using the arrow keys after an operator, `(` or `,` puts that cell in the formula; the cells a formula uses are outlined in colours.
- **Names**: select cells, type a name into the name box and press Enter. Use it in formulas (`=Rate*2`); typing it in the name box again jumps there. Names are letters, digits, `_` and `.`, and can't look like a cell.
