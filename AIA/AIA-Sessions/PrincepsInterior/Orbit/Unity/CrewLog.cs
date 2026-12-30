// Log the visual crew's native poses without referring to the observer session.
namespace Demeisen.F30.Lander;

internal static class Session
{
    internal static System.Action<string> Notify;
    internal static void NoteCrew(string value)
    {
        Notify?.Invoke(value);
    }
}
