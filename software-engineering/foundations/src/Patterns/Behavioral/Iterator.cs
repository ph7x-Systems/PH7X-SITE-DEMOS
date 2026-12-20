namespace Patterns.Behavioral.Iterator;

// The problem: code that walks the lines of an order should not depend on whether they
// are kept in an array, a list or something else.

public sealed record Line(string Sku, decimal Amount);

public sealed class Basket(params Line[] lines)
{
    #region pattern-iterator
    public interface IIterator
    {
        bool MoveNext();
        Line Current { get; }
    }

    public IIterator LinesOver(decimal amount) => new OverIterator(lines, amount);

    // The iterator keeps the position, so the basket can be walked twice at once.
    private sealed class OverIterator(Line[] lines, decimal amount) : IIterator
    {
        private int _index = -1;

        public Line Current => lines[_index];

        public bool MoveNext()
        {
            do
            {
                _index++;
            }
            while (_index < lines.Length && lines[_index].Amount <= amount);

            return _index < lines.Length;
        }
    }
    #endregion

    #region pattern-iterator-modern
    // The language has had this pattern built in since C# 2. `yield return` makes the
    // compiler write the iterator class, position included, and foreach consumes it.
    public IEnumerable<Line> EnumerateOver(decimal amount)
    {
        foreach (Line line in lines)
        {
            if (line.Amount > amount) yield return line;
        }
    }
    #endregion
}
