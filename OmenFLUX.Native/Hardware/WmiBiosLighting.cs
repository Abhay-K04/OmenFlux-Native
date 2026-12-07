using System;
using System.Management;
using OmenFLUX.Models;

namespace OmenFLUX.Hardware
{
    /// <summary>
    /// Direct WMI BIOS implementation for HP OMEN 16 keyboard lighting.
    /// Communicates with root\wmi:hpqBIntM using HP BIOS mailbox interface on ACPI\PNP0C14.
    /// Used for cold-boot initialization when elevated.
    /// </summary>
    public sealed class WmiBiosLighting
    {
        private const uint CmdLighting = 0x20009;
        private const uint SubGetZoneColors = 0x2;
        private const uint SubSetZoneColors = 0x3;
        private const int ColorOffset = 25;
        private static readonly byte[] SecuSign = { 0x53, 0x45, 0x43, 0x55 }; // "SECU"

        public bool IsAvailable()
        {
            try
            {
                var scope = new ManagementScope(@"\\.\root\wmi");
                scope.Connect();
                using var searcher = new ManagementObjectSearcher(scope, new ObjectQuery("SELECT * FROM hpqBIntM"));
                using ManagementObjectCollection results = searcher.Get();
                return results.Count > 0;
            }
            catch
            {
                return false;
            }
        }

        public bool SetZoneColors(RgbColor[] colors)
        {
            if (colors == null || colors.Length != 4)
                return false;

            try
            {
                var scope = new ManagementScope(@"\\.\root\wmi");
                scope.Connect();

                using var searcher = new ManagementObjectSearcher(scope, new ObjectQuery("SELECT * FROM hpqBIntM"));
                using ManagementObjectCollection results = searcher.Get();
                using var dataInClass = new ManagementClass(scope, new ManagementPath("hpqBDataIn"), null);

                foreach (ManagementObject item in results)
                {
                    using (item)
                    {
                        // Step 1: Read existing 128-byte buffer
                        using ManagementObject inData = dataInClass.CreateInstance();
                        inData["Command"] = CmdLighting;
                        inData["CommandType"] = SubGetZoneColors;
                        inData["Sign"] = SecuSign;
                        inData["Size"] = (uint)0;
                        inData["hpqBData"] = Array.Empty<byte>();

                        using ManagementBaseObject inParams = item.GetMethodParameters("hpqBIOSInt128");
                        inParams["InData"] = inData;
                        using ManagementBaseObject? outParams = item.InvokeMethod("hpqBIOSInt128", inParams, null);

                        byte[] buffer;
                        if (outParams?["OutData"] is ManagementBaseObject outData &&
                            outData["Data"] is byte[] existing &&
                            existing.Length >= 128)
                        {
                            buffer = (byte[])existing.Clone();
                        }
                        else
                        {
                            buffer = new byte[128];
                            buffer[0] = 4;
                        }

                        // Step 2: Patch colors at offset 25
                        for (int i = 0; i < 4; i++)
                        {
                            int idx = ColorOffset + i * 3;
                            buffer[idx] = colors[i].R;
                            buffer[idx + 1] = colors[i].G;
                            buffer[idx + 2] = colors[i].B;
                        }

                        // Step 3: Write back using subcommand 3
                        using ManagementObject inData2 = dataInClass.CreateInstance();
                        inData2["Command"] = CmdLighting;
                        inData2["CommandType"] = SubSetZoneColors;
                        inData2["Sign"] = SecuSign;
                        inData2["Size"] = (uint)buffer.Length;
                        inData2["hpqBData"] = buffer;

                        using ManagementBaseObject inParams2 = item.GetMethodParameters("hpqBIOSInt128");
                        inParams2["InData"] = inData2;
                        using ManagementBaseObject? outParams2 = item.InvokeMethod("hpqBIOSInt128", inParams2, null);

                        if (outParams2?["OutData"] is ManagementBaseObject outData2 &&
                            outData2["rwReturnCode"] != null)
                        {
                            return Convert.ToInt32(outData2["rwReturnCode"]) == 0;
                        }
                    }
                }
            }
            catch
            {
                // Silently fallback when non-elevated or unsupported
            }
            return false;
        }
    }
}
