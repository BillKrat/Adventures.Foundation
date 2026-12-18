using System.Diagnostics;

namespace Adventures.WebApi;

/// <summary>One database command a request ran: its text (parameter placeholders, never the values) and how long it took.</summary>
public sealed record DatabaseCommandTiming(string Statement, TimeSpan Duration);

/// <summary>
/// The database commands of the current request, heard from the activities Npgsql emits (source <c>Npgsql</c>), so no data access code changes.
/// SQL Server (the legacy mode) does not report this way: its requests are timed as a whole only.
/// </summary>
public sealed class DatabaseTrace
{
    private const int MaxCommands = 5000;
    private static readonly AsyncLocal<DatabaseTrace?> Current = new();

    private static readonly ActivityListener Listener = new()
    {
        ShouldListenTo = source => source.Name == "Npgsql",
        // Only inside a measured request; elsewhere no activity is created for our sake.
        Sample = (ref ActivityCreationOptions<ActivityContext> _) => Current.Value is null ? ActivitySamplingResult.None : ActivitySamplingResult.AllData,
        ActivityStopped = activity => Current.Value?.Add(activity),
    };

    static DatabaseTrace() => ActivitySource.AddActivityListener(Listener);

    private readonly List<DatabaseCommandTiming> _commands = [];

    /// <summary>Starts hearing the commands of this call chain; they stop being collected when the caller's context ends.</summary>
    public static DatabaseTrace Begin() => Current.Value = new DatabaseTrace();

    /// <summary>The trace of the request being measured, or null outside one (the commands of an unmeasured call are not counted).</summary>
    internal static DatabaseTrace? Active => Current.Value;

    public IReadOnlyList<DatabaseCommandTiming> Commands
    {
        get
        {
            lock (_commands)
            {
                return [.. _commands];
            }
        }
    }

    private void Add(Activity activity)
    {
        var statement = (activity.GetTagItem("db.statement") ?? activity.GetTagItem("db.query.text")) as string;
        if (string.IsNullOrWhiteSpace(statement))
        {
            return; // a connection being opened, not a command
        }

        lock (_commands)
        {
            if (_commands.Count < MaxCommands)
            {
                _commands.Add(new DatabaseCommandTiming(statement, activity.Duration));
            }
        }
    }
}
