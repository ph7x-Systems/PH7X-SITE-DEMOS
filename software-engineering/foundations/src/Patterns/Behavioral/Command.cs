namespace Patterns.Behavioral.Command;

// The problem: a change to the cart has to be remembered after it was made, so that it
// can be taken back. A method call leaves nothing behind; an object does.

public sealed class Cart
{
    public List<string> Skus { get; } = [];
}

#region pattern-command
public interface ICommand
{
    void Execute();
    void Undo();
}

public sealed class AddLine(Cart cart, string sku) : ICommand
{
    public void Execute() => cart.Skus.Add(sku);
    public void Undo() => cart.Skus.RemoveAt(cart.Skus.LastIndexOf(sku));
}

public sealed class History
{
    private readonly Stack<ICommand> _done = new();

    public void Run(ICommand command)
    {
        command.Execute();
        _done.Push(command);
    }

    public void UndoLast()
    {
        if (_done.TryPop(out ICommand? command)) command.Undo();
    }
}
#endregion

#region pattern-command-modern
// A command with nothing but Execute is an Action, and a closure carries its arguments.
// Undo is a second Action. The class returns when a command needs a name, has to be
// serialised, or is inspected before it runs.
public sealed class DelegateHistory
{
    private readonly Stack<Action> _undo = new();

    public void Run(Action execute, Action undo)
    {
        execute();
        _undo.Push(undo);
    }

    public void UndoLast()
    {
        if (_undo.TryPop(out Action? undo)) undo();
    }
}
#endregion
