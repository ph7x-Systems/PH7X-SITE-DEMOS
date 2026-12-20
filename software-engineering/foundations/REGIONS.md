# Regions

Every quotable part of the code is wrapped in `#region <name>` / `#endregion`. Names are unique across the solution.
The line count is the number of lines between the two markers. `tests/Pricing.Tests/RegionsTests.cs` fails the build's
tests when a name repeats, when a region grows past 45 lines, or when this table and the source disagree.

115 regions.

| Region | File | Lines | Shows |
| --- | --- | ---: | --- |
| `pattern-chain-of-responsibility` | `src/Patterns/Behavioral/ChainOfResponsibility.cs` | 30 | Chain of Responsibility: a discount request passed along approvers. |
| `pattern-command` | `src/Patterns/Behavioral/Command.cs` | 27 | Command: add-line requests as objects with a history and undo. |
| `pattern-command-modern` | `src/Patterns/Behavioral/Command.cs` | 18 | Command alternative: a pair of Action delegates. |
| `pattern-interpreter` | `src/Patterns/Behavioral/Interpreter.cs` | 31 | Interpreter: a small promotion-rule grammar as classes, evaluated against a basket. |
| `pattern-iterator` | `src/Patterns/Behavioral/Iterator.cs` | 26 | Iterator: a hand-written iterator over the lines above an amount. |
| `pattern-iterator-modern` | `src/Patterns/Behavioral/Iterator.cs` | 9 | Iterator alternative: IEnumerable<T> with yield return. |
| `pattern-mediator-colleagues` | `src/Patterns/Behavioral/Mediator.cs` | 32 | Mediator: the mediator interface and the three parts that know only it. |
| `pattern-mediator` | `src/Patterns/Behavioral/Mediator.cs` | 16 | Mediator: the checkout screen that holds how the parts affect each other. |
| `pattern-memento` | `src/Patterns/Behavioral/Memento.cs` | 34 | Memento: a cart that saves and restores its state through an opaque object. |
| `pattern-observer` | `src/Patterns/Behavioral/Observer.cs` | 23 | Observer: a product that notifies attached price observers. |
| `pattern-observer-modern` | `src/Patterns/Behavioral/Observer.cs` | 17 | Observer alternative: a C# event, with a note on IObservable<T>. |
| `pattern-state` | `src/Patterns/Behavioral/State.cs` | 42 | State: an order whose allowed operations depend on its state class. |
| `pattern-state-cancelled` | `src/Patterns/Behavioral/State.cs` | 7 | State: the terminal Cancelled state. |
| `pattern-strategy` | `src/Patterns/Behavioral/Strategy.cs` | 19 | Strategy: interchangeable shipping algorithms behind an interface. |
| `pattern-strategy-modern` | `src/Patterns/Behavioral/Strategy.cs` | 12 | Strategy alternative: a Func<decimal, decimal>. |
| `pattern-template-method` | `src/Patterns/Behavioral/TemplateMethod.cs` | 25 | Template Method: the base class fixes the steps, subclasses supply the tax. |
| `pattern-template-method-modern` | `src/Patterns/Behavioral/TemplateMethod.cs` | 11 | Template Method alternative: composition with a delegate. |
| `pattern-visitor` | `src/Patterns/Behavioral/Visitor.cs` | 30 | Visitor: shipping cost added as an operation without changing the item classes. |
| `pattern-visitor-modern` | `src/Patterns/Behavioral/Visitor.cs` | 21 | Visitor alternative: a switch expression over a record hierarchy closed only by convention, and what it gives up. |
| `pattern-abstract-factory` | `src/Patterns/Creational/AbstractFactory.cs` | 42 | Abstract Factory: a market supplies a matching tax rule and shipping rule. |
| `pattern-builder` | `src/Patterns/Creational/Builder.cs` | 29 | Builder: an order assembled step by step and validated at Build. |
| `pattern-builder-modern` | `src/Patterns/Creational/Builder.cs` | 9 | Builder alternative: object initialiser with required members. |
| `pattern-factory-method` | `src/Patterns/Creational/FactoryMethod.cs` | 17 | Factory Method: the checkout subclass decides which discount is created. |
| `pattern-factory-method-modern` | `src/Patterns/Creational/FactoryMethod.cs` | 6 | Factory Method alternative: a Func factory passed to one class. |
| `pattern-prototype` | `src/Patterns/Creational/Prototype.cs` | 8 | Prototype: an order template that clones itself with its own list. |
| `pattern-prototype-modern` | `src/Patterns/Creational/Prototype.cs` | 9 | Prototype alternative: a record copied with `with` over immutable members. |
| `pattern-singleton` | `src/Patterns/Creational/Singleton.cs` | 17 | Singleton: the classic form with Lazy<T>; the cost of global state is in the comment below it. |
| `pattern-adapter` | `src/Patterns/Structural/Adapter.cs` | 28 | Adapter: a legacy tax table behind the interface the pricing code expects. |
| `pattern-bridge` | `src/Patterns/Structural/Bridge.cs` | 40 | Bridge: two documents and two renderers that vary independently. |
| `pattern-composite` | `src/Patterns/Structural/Composite.cs` | 13 | Composite: a bundle of products and bundles priced like one product. |
| `pattern-decorator` | `src/Patterns/Structural/Decorator.cs` | 19 | Decorator: discount and tax wrapped around a base pricer. |
| `pattern-decorator-modern` | `src/Patterns/Structural/Decorator.cs` | 20 | Decorator alternative: a middleware-style pipeline of delegates. |
| `pattern-facade` | `src/Patterns/Structural/Facade.cs` | 18 | Facade: one call over stock, catalogue and payments. |
| `pattern-flyweight` | `src/Patterns/Structural/Flyweight.cs` | 22 | Flyweight: shared product information, quantity kept on the line. |
| `pattern-flyweight-modern` | `src/Patterns/Structural/Flyweight.cs` | 7 | Flyweight alternative: string interning. |
| `pattern-proxy` | `src/Patterns/Structural/Proxy.cs` | 31 | Proxy: a caching stand-in with the price source's interface. |
| `shared-contracts` | `src/Pricing/Contracts.cs` | 19 | The plain input and output records every stage shares: order data in, price breakdown out. |
| `catalogue-stages` | `src/Pricing/StageCatalogue.cs` | 44 | Every stage adapted to one signature, with the exception type each uses to reject input. |
| `catalogue-mappings` | `src/Pricing/StageCatalogue.cs` | 30 | Mapping raw order data into the Stage 04 and Stage 09 types, and a domain quote back out. |
| `stage00-input` | `src/Pricing/Stage00Unstructured/UnstructuredPricing.cs` | 16 | Unstructured code: validation and the subtotal with a label, a counter, a flag and goto. |
| `stage00-discounts` | `src/Pricing/Stage00Unstructured/UnstructuredPricing.cs` | 22 | Unstructured code: the three discounts as jumps between labels. |
| `stage00-totals` | `src/Pricing/Stage00Unstructured/UnstructuredPricing.cs` | 18 | Unstructured code: cap, shipping, tax, total and the shared reject label. |
| `stage01-input` | `src/Pricing/Stage01Procedural/ProceduralPricing.cs` | 23 | Structured code: validation and the subtotal with if and foreach only. |
| `stage01-discounts` | `src/Pricing/Stage01Procedural/ProceduralPricing.cs` | 42 | Structured code: the three discounts as nested conditionals with literal rates. |
| `stage01-totals` | `src/Pricing/Stage01Procedural/ProceduralPricing.cs` | 20 | Structured code: cap, shipping, tax and total at the end of the one long routine. |
| `stage02-price` | `src/Pricing/Stage02NamedFunctions/OrderPricing.cs` | 18 | The top routine after extraction: it reads as the list of rules. |
| `stage02-validate` | `src/Pricing/Stage02NamedFunctions/OrderPricing.cs` | 20 | Input validation as one named function. |
| `stage02-discounts` | `src/Pricing/Stage02NamedFunctions/OrderPricing.cs` | 27 | Subtotal, each discount and the cap as named functions. |
| `stage02-totals` | `src/Pricing/Stage02NamedFunctions/OrderPricing.cs` | 8 | Shipping, tax and the single rounding function. |
| `stage03-rounding-module` | `src/Pricing/Stage03Modules/Modules.cs` | 6 | Module hiding one decision: how money is rounded. |
| `stage03-subtotal-module` | `src/Pricing/Stage03Modules/Modules.cs` | 21 | Module hiding what a valid line is and how lines add up. |
| `stage03-discount-module` | `src/Pricing/Stage03Modules/Modules.cs` | 40 | Module hiding the discount table, the coupon and the cap behind two functions. |
| `stage03-shipping-module` | `src/Pricing/Stage03Modules/Modules.cs` | 9 | Module hiding the shipping fee and the free-shipping threshold. |
| `stage03-tax-module` | `src/Pricing/Stage03Modules/Modules.cs` | 12 | Module hiding which tax rates are valid and how tax is derived. |
| `stage03-price` | `src/Pricing/Stage03Modules/Modules.cs` | 15 | The orchestrator: knows the order of the steps and none of the numbers. |
| `stage04-money` | `src/Pricing/Stage04Encapsulation/Money.cs` | 21 | Money as a value type with arithmetic, comparison and one rounding operation. |
| `stage04-order-line` | `src/Pricing/Stage04Encapsulation/Order.cs` | 23 | An order line that cannot exist with a negative price or a quantity below one. |
| `stage04-order` | `src/Pricing/Stage04Encapsulation/Order.cs` | 34 | An order that validates lines, tier and coupon in its constructor and has no setters. |
| `stage04-price` | `src/Pricing/Stage04Encapsulation/OrderPricer.cs` | 43 | Pricing over the encapsulated types: no input validation left, rules still fixed branches. |
| `stage05-discount-policy` | `src/Pricing/Stage05Interfaces/DiscountPolicies.cs` | 7 | The IDiscountPolicy abstraction. |
| `stage05-policies` | `src/Pricing/Stage05Interfaces/DiscountPolicies.cs` | 34 | Three implementations: volume, loyalty and coupon. |
| `stage05-calculator` | `src/Pricing/Stage05Interfaces/PriceCalculator.cs` | 32 | The calculator that depends only on the abstraction and applies cap, shipping and tax. |
| `stage06-strategy-selection` | `src/Pricing/Stage06Strategy/Strategy.cs` | 15 | Policies chosen by name at run time. |
| `stage06-strategy-delegates` | `src/Pricing/Stage06Strategy/Strategy.cs` | 29 | The same rules as Func delegates, with two small combinators. |
| `stage06-strategy-pricer` | `src/Pricing/Stage06Strategy/Strategy.cs` | 35 | One pricer for both forms; an interface with one method becomes a delegate by method group. |
| `stage07-shipping-policy` | `src/Pricing/Stage07DependencyInjection/PricingService.cs` | 10 | A second injected dependency: the shipping policy and its flat-rate implementation. |
| `stage07-pricing-service` | `src/Pricing/Stage07DependencyInjection/PricingService.cs` | 31 | Constructor injection: the service states its dependencies and builds none of them. |
| `stage07-composition-root` | `src/Pricing/Stage07DependencyInjection/PricingService.cs` | 10 | The hand-written composition root that wires the object graph without a container. |
| `stage08-legacy-discounts` | `src/Pricing/Stage08Refactoring/LegacyPricing.cs` | 33 | Legacy code, first half: cryptic names, duplicated loops, magic numbers, repeated rounding. |
| `stage08-legacy-totals` | `src/Pricing/Stage08Refactoring/LegacyPricing.cs` | 21 | Legacy code, second half: the flag argument and its two near-identical branches. |
| `stage08-refactored-constants` | `src/Pricing/Stage08Refactoring/RefactoredPricing.cs` | 7 | After Replace Magic Number: every rate and threshold has a name. |
| `stage08-refactored-price` | `src/Pricing/Stage08Refactoring/RefactoredPricing.cs` | 25 | After Rename, Extract Function and Remove Flag Argument: the entry points. |
| `stage08-refactored-subtotal` | `src/Pricing/Stage08Refactoring/RefactoredPricing.cs` | 16 | After merging the duplicate loops: validation and summing in one pass. |
| `stage08-refactored-discounts` | `src/Pricing/Stage08Refactoring/RefactoredPricing.cs` | 24 | After Extract Function: one function for each discount and for the cap. |
| `stage08-refactored-totals` | `src/Pricing/Stage08Refactoring/RefactoredPricing.cs` | 5 | After Extract Function: shipping and the single rounding function. |
| `stage09-order-line` | `src/Pricing/Stage09Domain/Order.cs` | 21 | The domain's tier enumeration and an order line built from value objects. |
| `stage09-order-aggregate` | `src/Pricing/Stage09Domain/Order.cs` | 30 | The Order aggregate root: factory method, invariants, read-only lines. The class continues in stage09-order-price. |
| `stage09-order-price` | `src/Pricing/Stage09Domain/Order.cs` | 13 | The aggregate's pricing method: discounts from the policy, the cap, shipping, tax, total. |
| `stage09-quote` | `src/Pricing/Stage09Domain/Order.cs` | 9 | The result as domain types: a discount by name and the quote. |
| `stage09-discount-cap` | `src/Pricing/Stage09Domain/Rules.cs` | 9 | The 20% discount cap as an explicit, named domain rule. |
| `stage09-shipping-rule` | `src/Pricing/Stage09Domain/Rules.cs` | 8 | The shipping rule as a named domain rule. |
| `stage09-discount-policy` | `src/Pricing/Stage09Domain/Rules.cs` | 29 | The DiscountPolicy domain service: which discounts an order earns. |
| `stage09-domain-exception` | `src/Pricing/Stage09Domain/ValueObjects.cs` | 1 | The one exception type the domain uses to reject invalid input. |
| `stage09-money` | `src/Pricing/Stage09Domain/ValueObjects.cs` | 27 | Money value object with a private constructor and the currency rounding rule. |
| `stage09-percentage` | `src/Pricing/Stage09Domain/ValueObjects.cs` | 18 | Percentage value object: valid only from 0 to 100, and applying it yields rounded money. |
| `stage09-quantity` | `src/Pricing/Stage09Domain/ValueObjects.cs` | 9 | Quantity value object: at least one. |
| `stage09-coupon` | `src/Pricing/Stage09Domain/ValueObjects.cs` | 16 | Coupon value object: parsing accepts no code, accepts WELCOME10 and rejects anything else. |
| `stage10-adapters` | `src/Pricing/Stage10Boundaries/Adapters/InMemoryAdapters.cs` | 24 | In-memory adapters implementing the three ports. |
| `stage10-ports` | `src/Pricing/Stage10Boundaries/Application/PriceOrder.cs` | 18 | The ports the application owns: order repository, tax-rate provider, quote journal. |
| `stage10-use-case` | `src/Pricing/Stage10Boundaries/Application/PriceOrder.cs` | 19 | The PriceOrder use case: load, price through the domain, record, return. |
| `stage10-domain-order-id` | `src/Pricing/Stage10Boundaries/Domain/OrderId.cs` | 4 | The only addition to the domain: the identity by which an order is found. |
| `host-container-stage10` | `src/Pricing.Host/ContainerRoot.cs` | 25 | The Stage 10 use case registered in the container with singleton, scoped and transient lifetimes explained. |
| `host-container-stage07` | `src/Pricing.Host/ContainerRoot.cs` | 12 | Stage 07's hand-written graph expressed as container registrations. |
| `host-report` | `src/Pricing.Host/Report.cs` | 15 | The host's entry logic: every stage against every sample order. |
| `host-container-use` | `src/Pricing.Host/Report.cs` | 30 | Resolving from the container: one scope for each unit of work. |
| `host-lifetimes` | `src/Pricing.Host/Report.cs` | 22 | Observing the three lifetimes by comparing instances. |
| `host-line-format` | `src/Pricing.Host/Report.cs` | 3 | The culture-invariant format of one output line. |
| `host-sample-orders` | `src/Pricing.Host/SampleOrders.cs` | 24 | The three sample orders the host prices, with their hand-computed totals. |
| `test-architecture-rules` | `tests/Pricing.Tests/ArchitectureTests.cs` | 32 | The inward-dependency rules as tests, with a positive control. |
| `test-architecture-reflection` | `tests/Pricing.Tests/ArchitectureTests.cs` | 36 | How the rules are checked: reflection over the assembly's types, no extra package. |
| `test-composition-roots-agree` | `tests/Pricing.Tests/CompositionTests.cs` | 16 | The hand-written root and the container root give the same result for every row. |
| `test-lifetimes` | `tests/Pricing.Tests/CompositionTests.cs` | 41 | Singleton, scoped and transient lifetimes observed as instances. |
| `test-scope-validation` | `tests/Pricing.Tests/CompositionTests.cs` | 10 | A scoped service, and a transient that needs one, cannot be resolved from the root. |
| `test-invalid-input` | `tests/Pricing.Tests/InvalidInputTests.cs` | 12 | The theory that asks every stage to reject every invalid input. |
| `test-table-single-discounts` | `tests/Pricing.Tests/OrderCases.cs` | 22 | Table rows with hand arithmetic: no discount and each discount alone. |
| `test-table-volume-thresholds` | `tests/Pricing.Tests/OrderCases.cs` | 19 | Table rows: 1,000.00 and 5,000.00 exactly and one cent below. |
| `test-table-cap` | `tests/Pricing.Tests/OrderCases.cs` | 16 | Table rows: discounts below the cap, exactly at it and above it. |
| `test-table-shipping-boundary` | `tests/Pricing.Tests/OrderCases.cs` | 9 | Table rows: 200.00 after discount exactly and one cent below. |
| `test-table-rounding` | `tests/Pricing.Tests/OrderCases.cs` | 22 | Table rows: midpoints where rounding away from zero and to even differ. |
| `test-table-other` | `tests/Pricing.Tests/OrderCases.cs` | 19 | Table rows: coupon on a later order, tax rate zero, several lines, empty coupon. |
| `test-stage08-characterisation` | `tests/Pricing.Tests/Stage08CharacterisationTests.cs` | 44 | Characterisation tests as an abstract class, pinning current behaviour including the flag. |
| `test-stage08-both-classes` | `tests/Pricing.Tests/Stage08CharacterisationTests.cs` | 15 | The same characterisation tests bound to the legacy class and to the refactored class. |
| `test-tax-port-double` | `tests/Pricing.Tests/Stage10Tests.cs` | 27 | A test double for the tax-rate port, and the test that proves the rate comes through it. |
| `test-stage-equivalence` | `tests/Pricing.Tests/StageEquivalenceTests.cs` | 24 | The theory that runs every stage against every row of the table. |
| `test-strategy-substitution` | `tests/Pricing.Tests/StrategyTests.cs` | 31 | No policies means no discount; replacing a policy changes the result as computed by hand. |
