using Nullean.Argh;
using Nullean.Argh.Tests.InterruptHost;

var app = new ArghApp();
app.Map("done", Handlers.Done);
app.Map("wait", Handlers.Wait);
app.Map("timeout", Handlers.Timeout);
app.Map("ignore", Handlers.Ignore);

// One run per argument, and the last one's exit code.
var exitCode = 0;
foreach (var command in args)
	exitCode = await app.RunAsync([command]);
return exitCode;

internal static class Handlers
{
	public static void Done() => Console.WriteLine("done");

	/// <summary>Waits for the token that Ctrl+C cancels.</summary>
	public static async Task Wait(CancellationToken ct)
	{
		CtrlC.Press();
		await Task.Delay(TimeSpan.FromMinutes(1), ct);
	}

	/// <summary>Is cancelled by something else.</summary>
	public static void Timeout() => throw new TaskCanceledException("timed out");

	/// <summary>Finishes in spite of Ctrl+C.</summary>
	public static int Ignore(CancellationToken ct)
	{
		CtrlC.Press();
		ct.WaitHandle.WaitOne();
		return 3;
	}
}
