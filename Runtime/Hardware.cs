using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.NetworkInformation;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using UnityEngine;

namespace CCStudios.CCLicenses
{
    /// <summary>
    /// CC-HWID: identifies this computer by several independent parts instead of a single value.
    ///
    /// Each part is hashed together with the application name, so serial numbers never leave the computer. The
    /// server recognises the computer while most of its parts are the same: a new disk, more memory or a
    /// reinstalled system do not need a reset. Nothing is stored on the computer, so there is nothing to delete to
    /// look like a new one. It does not need administrator rights, and it works with Mono and with IL2CPP.
    ///
    /// Phones and macOS do not show serial numbers to games: there, the identifier of Unity is used.
    /// </summary>
    public static class Hardware
    {
        /// <summary>How many values are kept for each code. The codes and these limits are fixed by the server.</summary>
        private static readonly Dictionary<string, int> Limits = new Dictionary<string, int> { ["sm"] = 1, ["bb"] = 1, ["dk"] = 3, ["rm"] = 4, ["cp"] = 1, ["gp"] = 2, ["mc"] = 3, ["os"] = 1 };

        /// <summary>Many boards leave texts such as "Default string": they would be equal on thousands of computers.</summary>
        private static readonly Regex Placeholders = new Regex("^(TOBEFILLED.*|DEFAULTSTRING|SYSTEMSERIALNUMBER|(BASE|MOTHER)?BOARDSERIAL.*|SERIALNUMBER|NONE|NOTSPECIFIED|NOTAPPLICABLE|NOTAVAILABLE|NOTPROVIDED|UNKNOWN|INVALID|EMPTY|OEM|0?123456789.*|03000200040005000006000700080009)$");
        private static readonly string[] VirtualMakers = { "005056", "000C29", "000569", "080027", "00155D", "001C42" };

        public static string Id(string appName)
        {
            var parts = new SortedDictionary<string, SortedSet<string>>(StringComparer.Ordinal);
            void Add(string code, string value)
            {
                var clean = Regex.Replace((value ?? "").Trim(), @"\s+", " ").ToUpperInvariant();
                if (!IsReal(clean)) return;
                if (!parts.ContainsKey(code)) parts[code] = new SortedSet<string>(StringComparer.Ordinal);
                parts[code].Add(code + CCLicensesClient.Sha256(Encoding.UTF8.GetBytes($"cchwid1\n{appName}\n{code}\n{clean}")).Substring(0, 20));
            }

#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
            ReadFirmware(Add);
            ReadDisks(@"HARDWARE\DEVICEMAP\Scsi", Add);
            const string displays = @"SYSTEM\CurrentControlSet\Control\Class\{4d36e968-e325-11ce-bfc1-08002be10318}";
            foreach (var name in SubKeys(displays).Where(name => name.All(char.IsDigit)))
            {
                var device = Value(displays + "\\" + name, "MatchingDeviceId");
                if (device.StartsWith("pci", StringComparison.OrdinalIgnoreCase)) Add("gp", device);
            }
            Add("os", Value(@"SOFTWARE\Microsoft\Cryptography", "MachineGuid"));
            ReadNetworkCards(Add);
#elif UNITY_STANDALONE_LINUX || UNITY_EDITOR_LINUX
            ReadLinux(Add);
            ReadNetworkCards(Add);
#else
            Add("os", SystemInfo.deviceUniqueIdentifier);
#endif
            return "cch1." + string.Join(".", parts.SelectMany(part => part.Value.Take(Limits[part.Key])));
        }

        private static bool IsReal(string value)
        {
            var serial = Regex.Replace(value.Substring(value.LastIndexOf('|') + 1), "[^A-Z0-9]", "");
            return serial.Length >= 4 && serial.Distinct().Count() > 1 && !Placeholders.IsMatch(serial);
        }

#if UNITY_STANDALONE || UNITY_EDITOR
        private static void ReadNetworkCards(Action<string, string> add)
        {
            foreach (var card in NetworkInterface.GetAllNetworkInterfaces())
            {
                var mac = card.GetPhysicalAddress().ToString();
                var isCard = card.NetworkInterfaceType == NetworkInterfaceType.Ethernet || card.NetworkInterfaceType == NetworkInterfaceType.Wireless80211;
                // Random addresses (second bit of the first byte) and virtual machine adapters change too often.
                if (isCard && mac.Length == 12 && (Convert.ToByte(mac.Substring(0, 2), 16) & 3) == 0 && !VirtualMakers.Contains(mac.Substring(0, 6))) add("mc", mac);
            }
        }
#endif

#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
        // Direct calls to Windows: the Registry class is not in .NET Standard, and IL2CPP cannot start other programs.
        [DllImport("kernel32.dll")]
        private static extern uint GetSystemFirmwareTable(uint provider, uint table, byte[] buffer, uint size);

        [DllImport("advapi32.dll", CharSet = CharSet.Unicode, EntryPoint = "RegGetValueW")]
        private static extern int RegGetValue(IntPtr key, string subKey, string value, uint flags, IntPtr type, StringBuilder data, ref uint size);

        [DllImport("advapi32.dll", CharSet = CharSet.Unicode, EntryPoint = "RegOpenKeyExW")]
        private static extern int RegOpenKeyEx(IntPtr key, string subKey, uint options, uint rights, out IntPtr result);

        [DllImport("advapi32.dll", CharSet = CharSet.Unicode, EntryPoint = "RegEnumKeyExW")]
        private static extern int RegEnumKeyEx(IntPtr key, uint index, StringBuilder name, ref uint length, IntPtr reserved, IntPtr type, IntPtr typeLength, IntPtr time);

        [DllImport("advapi32.dll")]
        private static extern int RegCloseKey(IntPtr key);

        private static readonly IntPtr LocalMachine = new IntPtr(unchecked((int)0x80000002));

        private static string Value(string path, string name)
        {
            const uint textFrom64BitView = 0x00010002;
            uint size = 1024;
            var text = new StringBuilder((int)size / 2);
            return RegGetValue(LocalMachine, path, name, textFrom64BitView, IntPtr.Zero, text, ref size) == 0 ? text.ToString() : "";
        }

        private static List<string> SubKeys(string path)
        {
            const uint read64BitView = 0x20119;
            var names = new List<string>();
            if (RegOpenKeyEx(LocalMachine, path, 0, read64BitView, out var key) != 0) return names;
            for (uint i = 0; ; i++)
            {
                var name = new StringBuilder(256);
                uint length = 256;
                if (RegEnumKeyEx(key, i, name, ref length, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero) != 0) break;
                names.Add(name.ToString());
            }
            RegCloseKey(key);
            return names;
        }

        private static void ReadDisks(string path, Action<string, string> add)
        {
            var isDisk = Value(path, "DeviceType") == "DiskPeripheral" || Value(path, "Type") == "DiskPeripheral";
            if (isDisk && !Value(path, "Identifier").StartsWith("USB", StringComparison.OrdinalIgnoreCase)) add("dk", Value(path, "SerialNumber"));
            foreach (var name in SubKeys(path)) ReadDisks(path + "\\" + name, add);
        }

        /// <summary>
        /// The firmware table (SMBIOS): a list of structures. 1 = system, 2 = motherboard, 4 = processor, 17 = memory.
        /// </summary>
        private static void ReadFirmware(Action<string, string> add)
        {
            const uint smbios = 0x52534D42;
            var data = new byte[GetSystemFirmwareTable(smbios, 0, null, 0)];
            GetSystemFirmwareTable(smbios, 0, data, (uint)data.Length);
            for (var start = 8; start + 4 <= data.Length;)
            {
                int type = data[start], length = data[start + 1], next = start + length;
                if (length < 4 || next > data.Length || type == 127) return;
                var texts = new List<string>();
                while (next < data.Length && data[next] != 0)
                {
                    var stop = Array.IndexOf(data, (byte)0, next);
                    if (stop < 0) return;
                    texts.Add(new string(data.Skip(next).Take(stop - next).Select(letter => (char)letter).ToArray()).Trim());
                    next = stop + 1;
                }
                var first = start;
                string Text(int offset) => offset < length && data[first + offset] > 0 && data[first + offset] <= texts.Count ? texts[data[first + offset] - 1] : "";
                string Bytes(int offset, int count) => BitConverter.ToString(data, first + offset, count).Replace("-", "");

                if (type == 1 && length >= 24) add("sm", Bytes(8, 16));
                if (type == 2) add("bb", Text(5) + "|" + Text(7));
                if (type == 4 && length >= 17) add("cp", Bytes(8, 8) + "|" + Text(16));
                if (type == 17) add("rm", Text(0x1A) + "|" + Text(0x18));
                start = texts.Count == 0 ? next + 2 : next + 1;
            }
        }
#endif

#if !UNITY_STANDALONE_WIN && !UNITY_EDITOR_WIN && (UNITY_STANDALONE_LINUX || UNITY_EDITOR_LINUX)
        private static void ReadLinux(Action<string, string> add)
        {
            string Read(string path)
            {
                try { return File.ReadAllText(path).Trim(); }
                catch (Exception error) when (error is IOException || error is UnauthorizedAccessException) { return ""; }
            }
            string[] List(string path)
            {
                try { return Directory.GetFileSystemEntries(path); }
                catch (Exception error) when (error is IOException || error is UnauthorizedAccessException) { return new string[0]; }
            }

            // These two can only be read by root; without them the other parts are enough.
            add("sm", Read("/sys/class/dmi/id/product_uuid").Replace("-", ""));
            add("bb", Read("/sys/class/dmi/id/board_name") + "|" + Read("/sys/class/dmi/id/board_serial"));
            foreach (var disk in List("/dev/disk/by-id").Select(Path.GetFileName))
                if (Regex.IsMatch(disk, "^(nvme|ata|scsi|virtio)-(?!eui|nvme|.*-part[0-9]+$)")) add("dk", disk);
            add("cp", Regex.Match(Read("/proc/cpuinfo"), @"^model name\s*:\s*(.+)$", RegexOptions.Multiline).Groups[1].Value);
            foreach (var device in List("/sys/bus/pci/devices"))
                if (Read(device + "/class").StartsWith("0x03")) add("gp", Read(device + "/vendor") + Read(device + "/device") + Read(device + "/subsystem_device"));
            add("os", Read("/etc/machine-id"));
        }
#endif
    }
}
