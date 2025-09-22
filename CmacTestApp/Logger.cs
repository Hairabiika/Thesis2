using System;
using System.IO;

namespace Mag
{
    public static class Logger
    {
        private static readonly string LogPathTxt = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "SecOC_Log.txt");
        private static readonly string LogPathCsv = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "SecOC_Trace.csv");
        private static bool _csvHeaderWritten = false;

        public static void Log(string message)
        {
            string line = $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff}] {message}";
            File.AppendAllText(LogPathTxt, line + Environment.NewLine);
            Console.WriteLine(line);
        }

        public static void TracePdu(string direction, SecOCMessage msg, VerificationResult? vr = null)
        {
            using var sw = new StreamWriter(LogPathCsv, append: true);
            if (!_csvHeaderWritten)
            {
                sw.WriteLine("Timestamp,Direction,Channel,DestPdus,Payload,Freshness,ExpMac,CmpMac,Status,SessionIndex,CmacGenMs,CmacVerifyMs");
                _csvHeaderWritten = true;
            }

            string payload = Bytes(msg.Payload);
            string fresh   = Bytes(msg.Freshness);
            string expMac  = Bytes(msg.Mac);
            string cmpMac  = vr?.RecomputedMac.Length > 0 ? Bytes(vr.RecomputedMac) : Bytes(msg.Mac);
            string status  = vr?.Status.ToString() ?? "Ok";
            string dests   = string.Join('-', msg.DestPdus);

            sw.WriteLine($"{DateTime.Now:HH:mm:ss.fff},{direction},{msg.ChannelId},{dests},{payload},{fresh},{expMac},{cmpMac},{status},{msg.SessionIndex},{msg.CmacGenTimeMs:F3},{msg.CmacVerifyTimeMs:F3}");
        }

        public static void LogConfiguration(string setting, string value)
        {
            string logMessage = $"[CONFIG] {setting}: {value}";
            File.AppendAllText(LogPathTxt, $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff}] {logMessage}\n");
            Console.WriteLine(logMessage);

            if (_csvHeaderWritten)
            {
                File.AppendAllText(LogPathCsv, $"{DateTime.Now:HH:mm:ss.fff},CONFIG,{setting},{value},,\n");
            }
        }

        private static string Bytes(byte[] b) => BitConverter.ToString(b).Replace("-", "");
    }
}
