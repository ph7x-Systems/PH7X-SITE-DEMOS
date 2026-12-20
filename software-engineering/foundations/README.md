# The Foundations of Software Engineering: the example

One small pricing problem, written eleven times. The business rules never change; the
design does. Each stage is the same behaviour under a different idea of how code should
be organised, and the test suite proves the behaviour is the same by running one table
of orders against every stage.

The articles in the series quote this code by region name. `REGIONS.md` lists every
region, its file, its length and what it shows.

## Build, run, test

```
dotnet build -warnaserror
dotnet test
dotnet run --project src/Pricing.Host
./counterproof.sh
```

Requirements: the .NET 10 SDK (`global.json` pins major 10 and rolls forward to the
latest installed feature band). The projects target `net10.0` with the language version
the SDK selects for that target, nullable reference types and implicit usings enabled,
and warnings treated as errors. Packages: xunit, its Visual Studio runner and
Microsoft.NET.Test.Sdk in the test project; Microsoft.Extensions.DependencyInjection in
`Pricing.Host` and nowhere else.

## The rules

1. An order has lines (SKU, unit price, quantity), a customer tier (Standard, Silver,
   Gold), a flag for the customer's first order, and an optional coupon code.
2. Subtotal = sum of unit price times quantity.
3. Volume discount: 5% of the subtotal from 1,000.00; 10% from 5,000.00.
4. Loyalty discount: Silver 3%, Gold 7% of the subtotal.
5. Coupon `WELCOME10`: 10% of the subtotal, on a first order only. On a later order it
   is accepted and gives nothing. Any other non-empty code is invalid input.
6. Discounts add up; the total discount is capped at 20% of the subtotal.
7. Shipping is 7.50, free when the subtotal after discount is at least 200.00.
8. Tax is a rate passed in (default 0.23) on the subtotal after discount plus shipping.
9. Each discount, the cap, the tax and the total are rounded to two decimals, midpoints
   away from zero, when computed.
10. Rejected: no lines, a quantity below 1, a negative unit price, an unknown tier, an
    unknown coupon, a tax rate below 0 or above 1.

The result always carries the subtotal, each discount by name (`volume`, `loyalty`,
`coupon`, in that order), the total discount, shipping, tax and total.

## Projects

| Project | Kind | Contents |
| --- | --- | --- |
| `src/Pricing` | class library | The eleven stages, one folder and namespace each, plus the shared input and output records and the stage catalogue. |
| `src/Pricing.Host` | console app | Prices three sample orders with every stage; composes Stage 07 and the Stage 10 use case in a container. Its output is committed as `src/Pricing.Host/expected-output.txt`. |
| `src/Patterns` | class library | The 23 Gang of Four patterns, one file each, in the pricing and ordering domain. |
| `tests/Pricing.Tests` | xunit | Everything below under "What the tests prove". |

## The stages

| Stage | Namespace | What it shows |
| --- | --- | --- |
| 00 | `Stage00Unstructured` | One routine driven by `goto`, labels and a flag. A modern reconstruction of unstructured code, not a historical listing. Correct, and hard to see that it is. |
| 01 | `Stage01Procedural` | The same routine with structured control flow only: sequence, selection, iteration. Still one long method with literal numbers. |
| 02 | `Stage02NamedFunctions` | The logic cut into named functions. The top routine reads as the list of rules. |
| 03 | `Stage03Modules` | Static modules that each hide one decision likely to change (rounding, line validity, discounts, shipping, tax) behind a few functions. |
| 04 | `Stage04Encapsulation` | `Order`, `OrderLine` and `Money` as types that protect their own invariants. No public setters. The pricer stops validating orders. |
| 05 | `Stage05Interfaces` | `IDiscountPolicy` with three implementations. The calculator depends on the abstraction. |
| 06 | `Stage06Strategy` | Policies selected by name and combined at run time; the same rules as `Func` delegates beside them, with a note on when the interface is unnecessary. |
| 07 | `Stage07DependencyInjection` | Constructor injection and a hand-written composition root. No container. |
| 08 | `Stage08Refactoring` | `LegacyPricing` (long method, duplication, magic numbers, a flag argument) and `RefactoredPricing`, with the named steps between them. Both are kept. |
| 09 | `Stage09Domain` | Value objects (`Money`, `Percentage`, `Quantity`, `Coupon`), the `Order` aggregate, the discount cap as an explicit rule, a `DiscountPolicy` domain service. |
| 10 | `Stage10Boundaries` | Ports and adapters around the Stage 09 model: `Domain`, `Application` (the `PriceOrder` use case and its ports), `Adapters` (in memory). Dependencies point inward only. |

Stages 05, 06 and 07 build on the `Order` and `Money` types of Stage 04, and stages 06
and 07 reuse the policies of Stage 05. That is deliberate: a later idea is shown as a
change to the earlier code, not as a rewrite. Stage 10 reuses the Stage 09 domain
unchanged and adds `OrderId`.

## Which stages validate, and how

Every stage rejects every invalid input of rule 10.

| Stages | Rejects with | Where |
| --- | --- | --- |
| 00 to 03, 08 (both classes) | `ArgumentException` or a class derived from it | Inside the pricing routine or its functions. |
| 04 to 07 | `ArgumentException` or a class derived from it | In the constructors of `Order` and `OrderLine`; the tax rate in the pricer. |
| 09, 10 | `DomainException` | In the value objects and the aggregate's factory; the tax rate in `Percentage`. |

Stages 09 and 10 reject by exception throughout; no `Result` type is used.

## What the tests prove

- **Behaviour is preserved.** A table of 22 orders with hand-computed results (the
  arithmetic is in a comment above each row) runs against all 13 catalogue entries:
  stages 00 to 10, both forms of Stage 06 and both classes of Stage 08.
- **Invalid input is rejected** by every entry, with the exception type in the table
  above.
- **Strategies substitute.** No policies means no discount; replacing a policy changes
  the result to a value computed by hand; the interface form and the delegate form agree.
- **Composition roots agree.** The Stage 07 hand-written root and the host's container
  give the same result for every row; singleton, scoped and transient lifetimes are
  observed as instances.
- **Refactoring is safe.** Characterisation tests are written against `LegacyPricing`,
  and the same tests run unchanged against `RefactoredPricing`.
- **The boundary holds.** The use case runs with in-memory adapters and with a test
  double for the tax-rate port. An architecture test reads the compiled assembly and
  asserts that the domain names nothing from the application or the adapters, and the
  application nothing from the adapters. It inspects signatures, fields, properties and
  local variables by reflection; it does not decode method bodies, so a static call
  that leaves no local variable is outside what it can see. A positive control asserts
  that the allowed inward references are found by the same reading.
- **Patterns behave.** At least one behavioural test for each of the 23 patterns, and
  where a file shows a modern alternative, a test that both forms give the same result.
- **The host output is the committed output.** `Report.Lines()` is compared with
  `src/Pricing.Host/expected-output.txt`.
- **The regions are what `REGIONS.md` says.** Unique names, at most 45 lines, and the
  index matches the source.

## Counter-proof

`counterproof.sh` copies the solution to a temporary directory, requires the unmutated
tests to pass, then applies one `sed` edit at a time to the copy, thirteen in all (a rate, the cap, the
first-order condition, the shipping threshold, the rounding mode, two edits inside
`RefactoredPricing`) and requires the tests to fail each time. It prints `caught:` or
`NOT CAUGHT:` for each mutation, exits 1 if any is not caught, and removes the temporary
directory. A mutant that does not compile, or an edit that changes nothing, counts as
not caught.

## Patterns

`src/Patterns` holds one file for each pattern under `Creational/`, `Structural/` and
`Behavioral/`. Where modern C# offers a simpler form, it is in the same file in a second
region named `pattern-<name>-modern`: Builder, Factory Method, Prototype, Decorator,
Flyweight, Command, Iterator, Observer, Strategy, Template Method and Visitor. Singleton
is shown in its classic form with `Lazy<T>` and a comment on the cost of global state;
the container-managed singleton is in `src/Pricing.Host/ContainerRoot.cs`. The other
eleven patterns have no alternative here because none would be an honest simplification.

## Limits

- Money is a `decimal` with no currency. One currency is assumed throughout.
- The subtotal is not rounded; unit prices with more than two decimals are accepted.
- A SKU is carried and never checked. The rules do not constrain it.
- The in-memory adapters are not thread-safe.
