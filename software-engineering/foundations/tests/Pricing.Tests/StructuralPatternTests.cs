using Patterns.Structural.Adapter;
using Patterns.Structural.Composite;
using Patterns.Structural.Decorator;
using Patterns.Structural.Facade;
using Patterns.Structural.Proxy;
using Bridge = Patterns.Structural.Bridge;
using Flyweight = Patterns.Structural.Flyweight;

namespace Pricing.Tests;

public class StructuralPatternTests
{
    [Fact]
    public void Adapter_the_legacy_table_answers_through_the_interface_the_client_expects()
    {
        ITaxRates rates = new LegacyTaxTableAdapter(new LegacyTaxTable());

        Assert.Equal(0.23m, rates.RateFor("PT"));
        Assert.Equal(0.20m, rates.RateFor("GB"));
        Assert.Equal(0m, rates.RateFor("ZZ"));
    }

    [Fact]
    public void Bridge_documents_and_renderers_combine_freely()
    {
        Assert.Equal("Quote: net 100.00", new Bridge.Quote(new Bridge.TextRenderer()).Print(100.00m, 23.00m));
        Assert.Equal("Invoice: net 100.00, tax 23.00, total 123.00",
            new Bridge.Invoice(new Bridge.TextRenderer()).Print(100.00m, 23.00m));
        Assert.Equal("Quote,net,100.00", new Bridge.Quote(new Bridge.CsvRenderer()).Print(100.00m, 23.00m));
        Assert.Equal("Invoice,net,100.00\nInvoice,tax,23.00\nInvoice,total,123.00",
            new Bridge.Invoice(new Bridge.CsvRenderer()).Print(100.00m, 23.00m));
    }

    [Fact]
    public void Composite_a_bundle_of_products_and_bundles_is_priced_like_a_product()
    {
        IOrderItem pens = new Bundle(0.10m, new Product("PEN", 10.00m), new Product("PENCIL", 10.00m));
        IOrderItem desk = new Bundle(0.50m, new Product("NOTEBOOK", 25.00m), pens);

        // Pens: (10 + 10) x 0.90 = 18.00. Desk: (25 + 18) x 0.50 = 21.50.
        Assert.Equal(18.00m, pens.Price);
        Assert.Equal(21.50m, desk.Price);
    }

    [Fact]
    public void Decorator_each_wrapper_adds_one_responsibility()
    {
        IPricer pricer = new WithTax(new WithDiscount(new BasePricer(), 0.10m), 0.23m);

        // 100.00 x 0.90 x 1.23 = 110.70.
        Assert.Equal(110.70m, pricer.Price(100.00m));
        Assert.Equal(100.00m, new BasePricer().Price(100.00m));
    }

    [Fact]
    public void Decorator_and_a_pipeline_of_delegates_give_the_same_price()
    {
        IPricer decorated = new WithTax(new WithDiscount(new BasePricer(), 0.10m), 0.23m);
        Func<decimal, decimal> pipeline = Pipeline.Build(Pipeline.Discount(0.10m), Pipeline.Tax(0.23m));

        Assert.Equal(decorated.Price(100.00m), pipeline(100.00m));
        Assert.Equal(100.00m, Pipeline.Build()(100.00m));
    }

    [Fact]
    public void Facade_one_call_reserves_stock_prices_the_order_and_takes_payment()
    {
        Payments payments = new();
        OrderDesk desk = new(new Stock(), new Catalogue(), payments);

        Assert.Equal(new Receipt(true, 75.00m), desk.Place("NOTEBOOK", 3));
        Assert.Equal(new Receipt(false, 0m), desk.Place("NOTEBOOK", 3));
        Assert.Equal(75.00m, payments.Charged);
    }

    [Fact]
    public void Flyweight_lines_for_the_same_product_share_one_description()
    {
        Flyweight.ProductCatalogue catalogue = new();

        Flyweight.OrderLine first = new(catalogue.Get("NOTEBOOK"), 2);
        Flyweight.OrderLine second = new(catalogue.Get("NOTEBOOK"), 5);
        Flyweight.OrderLine other = new(catalogue.Get("PEN-SET"), 1);

        Assert.Same(first.Product, second.Product);
        Assert.NotSame(first.Product, other.Product);
        Assert.Equal(2, catalogue.Created);
    }

    [Fact]
    public void Flyweight_and_string_interning_both_hand_out_one_shared_instance()
    {
        string read = new(['N', 'O', 'T', 'E']);
        string readAgain = new(['N', 'O', 'T', 'E']);
        Flyweight.ProductCatalogue catalogue = new();

        Assert.NotSame(read, readAgain);
        Assert.Same(Flyweight.Skus.Shared(read), Flyweight.Skus.Shared(readAgain));
        Assert.Same(catalogue.Get(read), catalogue.Get(readAgain));
    }

    [Fact]
    public void Proxy_the_real_source_is_asked_once_for_each_sku()
    {
        RemotePriceSource remote = new();
        IPriceSource prices = new CachingPriceSource(remote);

        Assert.Equal(80.00m, prices.PriceOf("NOTEBOOK"));
        Assert.Equal(80.00m, prices.PriceOf("NOTEBOOK"));
        Assert.Equal(70.00m, prices.PriceOf("PEN-SET"));
        Assert.Equal(2, remote.Calls);
    }
}
