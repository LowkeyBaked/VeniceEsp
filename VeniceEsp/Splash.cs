using System;
using System.Text;
using System.Threading;

namespace VeniceEsp
{
    internal static class Splash
    {
        public static void Attach()
        {
            try
            {
                if (!Native.AllocConsole()) return;
                Console.Title = "Venice ESP - offset check";
                Console.OutputEncoding = Encoding.UTF8;
                Native.SetForegroundWindow(Native.GetConsoleWindow());
            }
            catch { }
        }

        public static void Detach()
        {
            try { Native.FreeConsole(); } catch { }
        }

        public static bool Run()
        {
            Console.WriteLine();
            Console.WriteLine("  Venice ESP - offset check");
            Console.WriteLine("  -------------------------");
            Console.WriteLine();

            var build = Offsets.DetectBuild();
            Console.WriteLine("  Detected Roblox build : " + (build ?? "not found"));

            if (build == null)
            {
                Console.WriteLine("  Cached offsets        : n/a");
                Console.WriteLine();
                Console.WriteLine("  Roblox does not appear to be installed or running.");
                Console.WriteLine("  You can continue, but Attach will fail until it is.");
                Offsets.StatusText = "No Roblox build detected.";
                return Wait();
            }

            var cached = Offsets.CachedVersionFor(build);
            Console.WriteLine("  Cached offsets        : " + (cached ?? "none for this build"));

            if (cached != null)
            {
                Offsets.LoadCacheInto(build);
                Console.WriteLine("  Loaded cached offsets for this build.");
            }

            Console.WriteLine();
            Console.Write("  Fetching offsets ... ");
            Offsets.FetchAsync().GetAwaiter().GetResult();
            Console.WriteLine();

            var fetched = Offsets.Version;

            if (!Offsets.Ready)
            {
                Console.WriteLine("  RESULT: FAILED - " + Offsets.StatusText);
                Console.WriteLine("  No usable offsets. Attach will be blocked.");
                Offsets.StatusText = "Offset fetch failed, nothing cached.";
                return Wait();
            }

            if (fetched != build)
            {
                if (cached != null)
                {
                    Console.WriteLine("  RESULT: FETCH FAILED - continuing on cached offsets.");
                    Offsets.StatusText = "Fetch failed; using cached offsets (may be stale).";
                }
                else
                {
                    Console.WriteLine("  RESULT: OUTDATED - server returned "
                                      + (fetched ?? "unknown") + ", you are on " + build + ".");
                    Console.WriteLine("  Expect wrong or missing boxes.");
                    Offsets.StatusText = "Offsets are for " + (fetched ?? "an unknown build") + " - OUTDATED.";
                }
                return Wait();
            }

            Console.WriteLine("  RESULT: UPDATED - offsets refreshed for " + build + ".");
            Console.WriteLine("  Offsets are current.");
            Offsets.StatusText = "Offsets current for " + build;
            return Wait();
        }

        static bool Wait()
        {
            Console.WriteLine();
            Console.WriteLine("  Press any key to open the menu, or Esc to quit.");
            try
            {
                return Console.ReadKey(true).Key != ConsoleKey.Escape;
            }
            catch
            {
                Thread.Sleep(1200);
                return true;
            }
        }
    }
}