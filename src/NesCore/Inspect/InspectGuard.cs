namespace NesCore.Inspect;

/// <summary>The index checks every viewer interface makes (<c>ArgumentOutOfRangeException</c> for a negative index or one past
/// the count), in one place for the cores.</summary>
public static class InspectGuard
{
    /// <summary>Throws <see cref="ArgumentOutOfRangeException"/> unless 0 &lt;= <paramref name="index"/> &lt; <paramref name="count"/>.</summary>
    public static void Index(int index, int count, [System.Runtime.CompilerServices.CallerArgumentExpression(nameof(index))] string? name = null)
    {
        if ((uint)index >= (uint)count) throw new ArgumentOutOfRangeException(name, index, $"must be 0 to {count - 1}");
    }
}
