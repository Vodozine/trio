// The machine is the outermost place. Before a field is read, the substrate reads the machine
// and says, plainly, which places it offers: pixels, keys, a pointer, sound out, a microphone,
// a clock, a disk, a network. A place the machine does not offer is said too, never hidden.
// Read-only: nothing here writes, opens or reaches past the machine's own edge.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net.NetworkInformation;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace Trio
{
    sealed class MachinePlace
    {
        public string Name;      // pixels, keys, pointer, sound out, microphone, a clock, a disk, a network
        public bool Offered;
        public string How;       // how the machine offers it, or why it does not
        public MachinePlace(string name, bool offered, string how) { Name = name; Offered = offered; How = how; }
        public override string ToString() { return Name + " — " + How; }
    }

    static class Machine
    {
        [DllImport("winmm.dll")] static extern uint waveOutGetNumDevs();
        [DllImport("winmm.dll")] static extern uint waveInGetNumDevs();
        [DllImport("user32.dll")] static extern int GetKeyboardType(int which);

        static List<MachinePlace> read;

        // What this machine offers, read once: the machine does not change under a field.
        public static List<MachinePlace> Places
        {
            get
            {
                if (read != null) return read;
                var p = new List<MachinePlace>();
                p.Add(Pixels());
                p.Add(Safe("keys", () => GetKeyboardType(0) != 0
                    ? new MachinePlace("keys", true, "a keyboard")
                    : new MachinePlace("keys", false, "no keyboard answers")));
                p.Add(Safe("pointer", () => SystemInformation.MousePresent
                    ? new MachinePlace("pointer", true, SystemInformation.MouseButtons + " buttons")
                    : new MachinePlace("pointer", false, "no pointer answers")));
                p.Add(Safe("sound out", () => { uint n = waveOutGetNumDevs();
                    return new MachinePlace("sound out", n > 0, n > 0 ? Count(n, "way") + " out" : "nothing to sound through"); }));
                p.Add(Safe("microphone", () => { uint n = waveInGetNumDevs();
                    return new MachinePlace("microphone", n > 0, n > 0 ? Count(n, "way") + " in" : "nothing listens"); }));
                p.Add(new MachinePlace("a clock", true, Stopwatch.IsHighResolution
                    ? "ticks, " + (Stopwatch.Frequency / 1000000.0).ToString("0.#") + " million a second" : "coarse ticks"));
                p.Add(Disk());
                p.Add(Network());
                read = p;
                return p;
            }
        }

        public static MachinePlace Place(string name)
        {
            foreach (var p in Places) if (p.Name == name) return p;
            return null;
        }

        // One line for a strip: offered places by name, then what it does not offer.
        public static string Line()
        {
            var offered = Places.Where(p => p.Offered).Select(p => p.Name).ToArray();
            var not = Places.Where(p => !p.Offered).Select(p => p.Name).ToArray();
            return "the machine offers " + string.Join(", ", offered)
                + (not.Length == 0 ? "" : " — not " + string.Join(", ", not));
        }

        // The whole statement, one place to a line: what --machine prints.
        public static string Statement()
        {
            var lines = new List<string>();
            lines.Add("the machine offers:");
            foreach (var p in Places.Where(x => x.Offered)) lines.Add("  " + p.Name.PadRight(11) + "  " + p.How);
            var not = Places.Where(x => !x.Offered).ToList();
            if (not.Count > 0)
            {
                lines.Add("the machine does not offer:");
                foreach (var p in not) lines.Add("  " + p.Name.PadRight(11) + "  " + p.How);
            }
            return string.Join(Environment.NewLine, lines.ToArray());
        }

        static MachinePlace Pixels()
        {
            return Safe("pixels", () => {
                var all = Screen.AllScreens;
                if (all.Length == 0) return new MachinePlace("pixels", false, "no screen answers");
                var b = Screen.PrimaryScreen.Bounds;
                return new MachinePlace("pixels", true, b.Width + "×" + b.Height
                    + (all.Length > 1 ? ", and " + Count((uint)(all.Length - 1), "more screen") : ""));
            });
        }

        static MachinePlace Disk()
        {
            return Safe("a disk", () => {
                string root = Path.GetPathRoot(TrioPaths.Store);
                var d = new DriveInfo(root);
                if (!d.IsReady) return new MachinePlace("a disk", false, root + " is not ready");
                return new MachinePlace("a disk", true, root.TrimEnd('\\') + ", " + (d.AvailableFreeSpace / 1073741824L) + " GB free");
            });
        }

        // The network: only adapters that reach past the machine (not the loopback, not tunnels), and only while up.
        static MachinePlace Network()
        {
            return Safe("a network", () => {
                var real = NetworkInterface.GetAllNetworkInterfaces()
                    .Where(n => n.NetworkInterfaceType != NetworkInterfaceType.Loopback
                             && n.NetworkInterfaceType != NetworkInterfaceType.Tunnel).ToList();
                var up = real.Where(n => n.OperationalStatus == OperationalStatus.Up
                             && n.GetIPProperties().GatewayAddresses.Count > 0).ToList();
                // A physical way out first; a tunnel (Tailscale, a VPN) rides on one and is named as a tunnel.
                var physical = up.Where(Physical).ToList();
                var tunnels = up.Where(n => !Physical(n)).ToList();
                if (physical.Count > 0)
                    return new MachinePlace("a network", true, Kind(physical[0]) + ", link up"
                        + (physical.Count > 1 ? ", and " + Count((uint)(physical.Count - 1), "more way") + " out" : "")
                        + (tunnels.Count > 0 ? "; " + string.Join(", ", tunnels.Select(t => "a tunnel (" + t.Name + ")").ToArray()) + " through it" : ""));
                if (up.Count > 0)
                    return new MachinePlace("a network", true, "only " + string.Join(", ", tunnels.Select(t => "a tunnel (" + t.Name + ")").ToArray()));
                if (real.Count > 0)
                    return new MachinePlace("a network", false, Count((uint)real.Count, "adapter") + ", no link out");
                return new MachinePlace("a network", false, "no adapter answers");
            });
        }

        static bool Physical(NetworkInterface n)
        {
            return n.NetworkInterfaceType == NetworkInterfaceType.Wireless80211
                || n.NetworkInterfaceType == NetworkInterfaceType.Ethernet && !n.Description.Contains("Virtual");
        }

        static string Kind(NetworkInterface n)
        {
            switch (n.NetworkInterfaceType)
            {
                case NetworkInterfaceType.Wireless80211: return "wireless";
                case NetworkInterfaceType.Ethernet: return "a cable";
                default: return n.NetworkInterfaceType.ToString().ToLowerInvariant();
            }
        }

        static string Count(uint n, string what) { return n + " " + what + (n == 1 ? "" : "s"); }

        // Asking the machine may fail; the failure is said as the place's state, never thrown.
        static MachinePlace Safe(string name, Func<MachinePlace> ask)
        {
            try { return ask(); }
            catch (Exception ex) { return new MachinePlace(name, false, "the machine would not say (" + ex.GetType().Name + ")"); }
        }
    }
}
