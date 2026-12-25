using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Pipes;
using System.Text;
using System.Threading;

namespace EgyptPlayer.Services
{
    /// <summary>
    /// Keeps one player window: a second launch (e.g. double-clicking another video)
    /// sends its files to the running window through a named pipe.
    /// </summary>
    public static class SingleInstance
    {
        const string MutexName = "Local\\EgyptPlayer_SingleInstance_7C1E";
        static string PipeName => "EgyptPlayer_Pipe_" + Environment.UserName;
        static Mutex _mutex;

        public static bool IsFirst()
        {
            _mutex = new Mutex(true, MutexName, out bool created);
            return created;
        }

        public static bool Send(string[] args)
        {
            try
            {
                NativeMethods.AllowSetForegroundWindow(-1);
                // CurrentUserOnly: only talk to a player started by the same Windows user
                using var client = new NamedPipeClientStream(".", PipeName, PipeDirection.Out, PipeOptions.CurrentUserOnly);
                client.Connect(5000);      // the first window may still be starting
                using var w = new StreamWriter(client, new UTF8Encoding(false));
                foreach (var a in args)
                {
                    var p = a;
                    try { if (!MediaFormats.IsUrl(a)) p = Path.GetFullPath(a); } catch { }
                    w.WriteLine(p);
                }
                w.Flush();
                return true;
            }
            catch { return false; }
        }

        public static void StartServer(Action<string[]> onReceive)
        {
            var t = new Thread(() =>
            {
                int failures = 0;
                while (failures < 5)
                {
                    try
                    {
                        using var server = new NamedPipeServerStream(PipeName, PipeDirection.In, 1, PipeTransmissionMode.Byte, PipeOptions.CurrentUserOnly);
                        server.WaitForConnection();
                        using var r = new StreamReader(server, Encoding.UTF8);
                        var list = new List<string>();
                        string line;
                        while ((line = r.ReadLine()) != null && list.Count < 10000)
                            if (line.Length > 0 && line.Length < 32768) list.Add(line);
                        onReceive(list.ToArray());
                        failures = 0;
                    }
                    catch (Exception ex)
                    {
                        failures++;
                        AppPaths.Log(ex);
                        Thread.Sleep(1000);
                    }
                }
            })
            { IsBackground = true, Name = "EgyptPlayer.Pipe" };
            t.Start();
        }
    }
}
