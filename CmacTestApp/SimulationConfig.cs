using System.IO;
using System.Text.Json;

namespace Mag
{
    public class SimulationConfig
    {
        public string MasterKey { get; set; } = "2B7E151628AED2A6ABF7158809CF4F3C";
        public int MacLen { get; set; } = 8;
        public int RotateEvery { get; set; } = 1000;
        public int Window { get; set; } = 64;
        public double AttackRate { get; set; } = 0.1;

        public static SimulationConfig Load(string path)
        {
            if (!File.Exists(path)) return new SimulationConfig();
            string json = File.ReadAllText(path);
            return JsonSerializer.Deserialize<SimulationConfig>(json) ?? new SimulationConfig();
        }
    }
}
