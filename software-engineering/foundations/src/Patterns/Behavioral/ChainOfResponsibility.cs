namespace Patterns.Behavioral.ChainOfResponsibility;

// The problem: who may approve a discount depends on its size, and whoever asks should
// not have to know the hierarchy. The request goes up a line of approvers. The sender
// does not know who will answer.

#region pattern-chain-of-responsibility
public abstract class Approver
{
    private Approver? _next;

    public Approver Then(Approver next)
    {
        _next = next;
        return next;
    }

    public string Approve(decimal discountRate) =>
        CanApprove(discountRate) ? Title
        : _next is null ? "rejected"
        : _next.Approve(discountRate);

    protected abstract string Title { get; }
    protected abstract bool CanApprove(decimal discountRate);
}

public sealed class SalesAssistant : Approver
{
    protected override string Title => "sales assistant";
    protected override bool CanApprove(decimal discountRate) => discountRate <= 0.05m;
}

public sealed class SalesManager : Approver
{
    protected override string Title => "sales manager";
    protected override bool CanApprove(decimal discountRate) => discountRate <= 0.20m;
}
#endregion
