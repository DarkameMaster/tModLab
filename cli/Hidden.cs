using System.ComponentModel;
using System.Diagnostics;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Text;

namespace TModLabCli;

/// <summary>
/// Windows only: starts a process on a desktop of its own that is never shown. Its windows do not appear on the person's screen or taskbar
/// and cannot take the focus, not even for a moment (a window that flashes is enough to take a video out of full screen).
/// </summary>
static class Hidden
{
	const string Desktop = "tModLab";

	/// <summary>With onError, the process gets pipes that are read line by line; without them, it gets no output at all.</summary>
	public static Process Start(ProcessStartInfo info, Action<string> onOutput = null, Action<string> onError = null) {
		var own = new SecurityAttributes { Size = Marshal.SizeOf<SecurityAttributes>(), Inherit = 1 };
		// The game inherits this handle, so the desktop lives exactly as long as the game.
		nint desktop = CreateDesktop(Desktop, 0, 0, 0, 0x10000000, ref own);
		if (desktop == 0)
			throw new Win32Exception();
		using var nul = File.OpenHandle("NUL", FileMode.Open, FileAccess.ReadWrite, FileShare.ReadWrite);
		SetHandleInformation(nul.DangerousGetHandle(), 1, 1);
		var pipes = onError == null ? null : new[] { new AnonymousPipeServerStream(PipeDirection.In, HandleInheritability.Inheritable), new AnonymousPipeServerStream(PipeDirection.In, HandleInheritability.Inheritable) };
		nint input = nul.DangerousGetHandle(), output = pipes?[0].ClientSafePipeHandle.DangerousGetHandle() ?? input, error = pipes?[1].ClientSafePipeHandle.DangerousGetHandle() ?? input;
		// Only these handles are inherited: the console and pipes of whoever called us are not, or they would wait for the game.
		nint[] inherited = new[] { desktop, input, output, error }.Distinct().ToArray();
		nint size = 0;
		InitializeProcThreadAttributeList(0, 1, 0, ref size);
		nint list = Marshal.AllocHGlobal(size), handles = Marshal.AllocHGlobal(inherited.Length * nint.Size), environment = Marshal.StringToHGlobalUni(Block(info));
		bool ready = false;
		try {
			Marshal.Copy(inherited, 0, handles, inherited.Length);
			if (!(ready = InitializeProcThreadAttributeList(list, 1, 0, ref size)) || !UpdateProcThreadAttribute(list, 0, 0x00020002, handles, inherited.Length * nint.Size, 0, 0))
				throw new Win32Exception();
			var startup = new StartupInfo { Size = Marshal.SizeOf<StartupInfo>(), Desktop = Desktop, Flags = 0x100, Input = input, Output = output, Error = error, Attributes = list };
			var line = new StringBuilder(string.Join(" ", info.ArgumentList.Prepend(info.FileName).Select(Quote)));
			// EXTENDED_STARTUPINFO_PRESENT | CREATE_UNICODE_ENVIRONMENT | CREATE_NO_WINDOW
			if (!CreateProcess(null, line, 0, 0, true, 0x00080000 | 0x00000400 | 0x08000000, environment, info.WorkingDirectory, ref startup, out var made))
				throw new Win32Exception();
			Process process;
			try {
				process = Process.GetProcessById(made.Pid);
				_ = process.SafeHandle; // held from now on: the exit code can be read after it ends
			}
			finally {
				CloseHandle(made.Thread);
				CloseHandle(made.Process);
			}
			if (pipes != null) {
				Read(pipes[0], onOutput);
				Read(pipes[1], onError);
			}
			return process;
		}
		finally {
			if (ready)
				DeleteProcThreadAttributeList(list);
			Marshal.FreeHGlobal(list);
			Marshal.FreeHGlobal(handles);
			Marshal.FreeHGlobal(environment);
			CloseDesktop(desktop);
			foreach (var p in pipes ?? Array.Empty<AnonymousPipeServerStream>())
				p.DisposeLocalCopyOfClientHandle();
		}
	}

	static void Read(Stream pipe, Action<string> line) {
		new Thread(() => {
			using var reader = new StreamReader(pipe, Encoding.UTF8);
			while (reader.ReadLine() is string l)
				line(l);
		}) { IsBackground = true }.Start();
	}

	static string Block(ProcessStartInfo info) =>
		string.Concat(info.Environment.Where(v => v.Value != null).OrderBy(v => v.Key, StringComparer.OrdinalIgnoreCase).Select(v => $"{v.Key}={v.Value}\0")) + "\0";

	/// <summary>The rules of CommandLineToArgvW: backslashes count only before a quote.</summary>
	static string Quote(string a) {
		if (a.Length > 0 && a.IndexOfAny(new[] { ' ', '\t', '"' }) < 0)
			return a;
		var b = new StringBuilder("\"");
		int slashes = 0;
		foreach (char c in a) {
			if (c == '"')
				b.Append('\\', slashes + 1);
			slashes = c == '\\' ? slashes + 1 : 0;
			b.Append(c);
		}
		return b.Append('\\', slashes).Append('"').ToString();
	}

	[StructLayout(LayoutKind.Sequential)]
	struct SecurityAttributes { public int Size; public nint Descriptor; public int Inherit; }

	[StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
	struct StartupInfo
	{
		public int Size;
		public string Reserved, Desktop, Title;
		public int X, Y, Width, Height, Columns, Rows, Fill, Flags;
		public short Show, Reserved2;
		public nint Reserved3, Input, Output, Error, Attributes;
	}

	[StructLayout(LayoutKind.Sequential)]
	struct ProcessInfo { public nint Process, Thread; public int Pid, Tid; }

	[DllImport("user32.dll", EntryPoint = "CreateDesktopW", CharSet = CharSet.Unicode, SetLastError = true)]
	static extern nint CreateDesktop(string name, nint device, nint mode, int flags, uint access, ref SecurityAttributes security);
	[DllImport("user32.dll")]
	static extern bool CloseDesktop(nint desktop);
	[DllImport("kernel32.dll", EntryPoint = "CreateProcessW", CharSet = CharSet.Unicode, SetLastError = true)]
	static extern bool CreateProcess(string app, StringBuilder line, nint process, nint thread, bool inherit, uint flags, nint environment, string folder, ref StartupInfo startup, out ProcessInfo made);
	[DllImport("kernel32.dll", SetLastError = true)]
	static extern bool InitializeProcThreadAttributeList(nint list, int count, int flags, ref nint size);
	[DllImport("kernel32.dll", SetLastError = true)]
	static extern bool UpdateProcThreadAttribute(nint list, uint flags, nint attribute, nint value, nint size, nint previous, nint returned);
	[DllImport("kernel32.dll")]
	static extern void DeleteProcThreadAttributeList(nint list);
	[DllImport("kernel32.dll")]
	static extern bool SetHandleInformation(nint handle, uint mask, uint flags);
	[DllImport("kernel32.dll")]
	static extern bool CloseHandle(nint handle);
}
