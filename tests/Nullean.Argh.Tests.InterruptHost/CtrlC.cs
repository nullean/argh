using System.Runtime.InteropServices;

namespace Nullean.Argh.Tests.InterruptHost;

/// <summary>Sends this process what the terminal sends it for Ctrl+C.</summary>
internal static class CtrlC
{
	private const int Sigint = 2;
	private const uint CtrlCEvent = 0;

	public static void Press()
	{
		if (!OperatingSystem.IsWindows())
		{
			_ = kill(Environment.ProcessId, Sigint);
			return;
		}

		// Windows sends the event to every process of the console, so this one needs a console of its own.
		if (GetConsoleProcessList(new uint[1], 1) != 1)
			throw new InvalidOperationException("Start the host with CreateNoWindow.");
		_ = SetConsoleCtrlHandler(0, false);
		if (!GenerateConsoleCtrlEvent(CtrlCEvent, 0))
			throw new InvalidOperationException($"GenerateConsoleCtrlEvent failed: {Marshal.GetLastPInvokeError()}");
	}

	[DllImport("libc")]
	private static extern int kill(int pid, int signal);

	[DllImport("kernel32")]
	private static extern uint GetConsoleProcessList(uint[] processes, uint count);

	[DllImport("kernel32")]
	private static extern bool SetConsoleCtrlHandler(nint handler, bool add);

	[DllImport("kernel32", SetLastError = true)]
	private static extern bool GenerateConsoleCtrlEvent(uint ctrlEvent, uint processGroup);
}
