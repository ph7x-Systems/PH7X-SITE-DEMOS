namespace Patterns.Behavioral.Interpreter;

// The problem: promotion conditions are written by people who do not write C#, so the
// conditions are a small language, each construct of it a class. The language here
// says when a promotion applies:
//
//   rule := subtotal >= amount | tier = name | rule and rule | rule or rule | not rule
//
// The pattern covers evaluation only. Turning text into this tree is a parser's job.

#region pattern-interpreter
public sealed record Basket(decimal Subtotal, string Tier);

public interface IRule
{
    bool Interpret(Basket basket);
}

public sealed record SubtotalAtLeast(decimal Amount) : IRule
{
    public bool Interpret(Basket basket) => basket.Subtotal >= Amount;
}

public sealed record TierIs(string Tier) : IRule
{
    public bool Interpret(Basket basket) => basket.Tier == Tier;
}

public sealed record And(IRule Left, IRule Right) : IRule
{
    public bool Interpret(Basket basket) => Left.Interpret(basket) && Right.Interpret(basket);
}

public sealed record Or(IRule Left, IRule Right) : IRule
{
    public bool Interpret(Basket basket) => Left.Interpret(basket) || Right.Interpret(basket);
}

public sealed record Not(IRule Inner) : IRule
{
    public bool Interpret(Basket basket) => !Inner.Interpret(basket);
}
#endregion
