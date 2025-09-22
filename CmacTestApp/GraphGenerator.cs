using System;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Collections.Generic;

namespace Mag
{
    public static class GraphGenerator
    {
        // ================== PUBLIC GRAPH METHODS ==================
        public static void GenerateLatencyGraph(string csvPath, string outputPng)
        {
            var values = ExtractColumn(csvPath, "CmacGenMs");
            DrawLineGraph(values, outputPng, "CMAC Generation Time", "Message Index", "Time (ms)");
        }

        public static void GenerateVerificationLatencyGraph(string csvPath, string outputPng)
        {
            var values = ExtractColumn(csvPath, "CmacVerifyMs");
            DrawLineGraph(values, outputPng, "Verification Latency", "Message Index", "Time (ms)");
        }

        public static void GenerateErrorRateGraph(string csvPath, string outputPng)
        {
            var lines = File.ReadAllLines(csvPath).Skip(1);
            var header = File.ReadLines(csvPath).First().Split(',');

            int pduCol = Array.IndexOf(header, "DestPdus");
            int statusCol = Array.IndexOf(header, "Status");

            var groups = lines
            .Select(l => l.Split(','))
            .Where(p => p.Length > Math.Max(pduCol, statusCol))
            .SelectMany(p =>
            {
                string status = p[statusCol].Trim();
                var pdus = p[pduCol].Split(new[] { '-', ',' }, StringSplitOptions.RemoveEmptyEntries)
                                     .Select(d => d.Trim());
                return pdus.Select(d => new { Pdu = d, Status = status });
            })
            .Where(x => !string.IsNullOrEmpty(x.Pdu) && !x.Pdu.Equals("DestPdus", StringComparison.OrdinalIgnoreCase))
            .GroupBy(x => x.Pdu)
            .Select(g =>
            {
                int total = g.Count();
                int errors = g.Count(x => !string.Equals(x.Status, "Ok", StringComparison.OrdinalIgnoreCase) && !string.IsNullOrEmpty(x.Status));
                double rate = total == 0 ? 0 : (errors * 100.0 / total);
                return (label: g.Key, value: rate);
            })
            .OrderBy(g => g.label) // optional: sort by PDU
            .ToList();



            DrawBarGraph(groups, outputPng, "Error Rate (%) per PDU", "PDU ID", "Error %");
        }

        public static void GenerateThroughputGraph(string csvPath, string outputPng)
        {
            var lines = new List<string>();
            using (var fs = new FileStream(csvPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
            using (var reader = new StreamReader(fs))
            {
                reader.ReadLine(); // skip header
                while (!reader.EndOfStream)
                    lines.Add(reader.ReadLine());
            }

            var buckets = lines.Select(l => l.Split(','))
                               .Where(p => p.Length > 0)
                               .Select(p =>
                               {
                                   var ts = p[0]; // Timestamp column
                                   if (TimeSpan.TryParse(ts, out TimeSpan t))
                                       return t.Minutes * 60 + t.Seconds;
                                   else
                                       return -1;
                               })
                               .Where(sec => sec >= 0)
                               .GroupBy(sec => sec)
                               .Select(g => (time: g.Key.ToString(), count: g.Count()))
                               .OrderBy(b => int.Parse(b.time))
                               .ToList();

            var values = buckets.Select(b => (label: b.time, value: (double)b.count)).ToList();
            DrawLineGraph(values, outputPng, "Throughput (Messages per Second)", "Time (s)", "Messages");
        }

        // ================== HELPERS ==================
        private static List<(string label, double value)> ExtractColumn(string csvPath, string colName)
        {
            var header = File.ReadLines(csvPath).First().Split(',');
            int colIndex = Array.IndexOf(header, colName);

            return File.ReadAllLines(csvPath)
                       .Skip(1)
                       .Select((line, i) =>
                       {
                           var parts = line.Split(',');
                           double v = 0.0;
                           if (parts.Length > colIndex)
                               double.TryParse(parts[colIndex], out v);
                           return (label: i.ToString(), value: v);
                       }).ToList();
        }

        private static void DrawLineGraph(List<(string label, double value)> values, string outputPng,
                                          string title, string xLabel, string yLabel)
        {
            int width = 800, height = 400;
            using var bmp = new Bitmap(width, height);
            using var g = Graphics.FromImage(bmp);
            g.Clear(Color.White);

            // Axes
            g.DrawLine(Pens.Black, 50, height - 40, width - 20, height - 40); // X
            g.DrawLine(Pens.Black, 50, 20, 50, height - 40);                  // Y

            double maxValue = values.Max(v => v.value);
            double xStep = (width - 70) / (double)Math.Max(1, values.Count - 1);
            double yScale = (height - 60) / Math.Max(1, maxValue);

            // Draw line
            PointF[] poly = values.Select((val, i) =>
                new PointF((float)(50 + i * xStep), (float)(height - 40 - val.value * yScale)))
                .ToArray();
            g.DrawLines(Pens.Blue, poly);

            // Draw X axis labels
            int xLabelStep = Math.Max(1, values.Count / 10);
            for (int i = 0; i < values.Count; i += xLabelStep)
            {
                float x = (float)(50 + i * xStep);
                g.DrawLine(Pens.Black, x, height - 40, x, height - 35);
                g.DrawString(values[i].label, new Font("Arial", 8), Brushes.Black, x - 10, height - 30);
            }

            // Draw Y axis labels
            int ySteps = 5;
            for (int i = 0; i <= ySteps; i++)
            {
                double val = maxValue * i / ySteps;
                float y = (float)(height - 40 - val * yScale);
                g.DrawLine(Pens.Black, 45, y, 50, y);
                g.DrawString(val.ToString("0.##"), new Font("Arial", 8), Brushes.Black, 5, y - 7);
            }

            g.DrawString(title, new Font("Arial", 12), Brushes.Black, width / 2 - 80, 5);
            g.DrawString(xLabel, new Font("Arial", 10), Brushes.Black, width / 2 - 20, height - 20);
            g.DrawString(yLabel, new Font("Arial", 10), Brushes.Black, 5, height / 2 - 20);

            bmp.Save(outputPng, System.Drawing.Imaging.ImageFormat.Png);
        }

        private static void DrawBarGraph(List<(string label, double value)> values, string outputPng,
                                         string title, string xLabel, string yLabel)
        {
            int width = 800, height = 400;
            using var bmp = new Bitmap(width, height);
            using var g = Graphics.FromImage(bmp);
            g.Clear(Color.White);

            int barWidth = (width - 80) / Math.Max(1, values.Count);
            double maxValue = Math.Max(1, values.Max(v => v.value));

            // Draw bars
            for (int i = 0; i < values.Count; i++)
            {
                int barHeight = (int)(values[i].value / maxValue * (height - 80));
                g.FillRectangle(Brushes.Red, 60 + i * barWidth, height - 40 - barHeight, barWidth - 10, barHeight);
            }

            // X axis labels
            for (int i = 0; i < values.Count; i++)
            {
                float x = 60 + i * barWidth;
                g.DrawLine(Pens.Black, x, height - 40, x, height - 35);
                g.DrawString(values[i].label, new Font("Arial", 8), Brushes.Black, x, height - 30);
            }

            // Y axis labels
            int ySteps = 5;
            for (int i = 0; i <= ySteps; i++)
            {
                double val = maxValue * i / ySteps;
                float y = (float)(height - 40 - val / maxValue * (height - 80));
                g.DrawLine(Pens.Black, 55, y, 60, y);
                g.DrawString(val.ToString("0.##") + "%", new Font("Arial", 8), Brushes.Black, 5, y - 7);
            }

            g.DrawString(title, new Font("Arial", 12), Brushes.Black, width / 2 - 80, 10);
            g.DrawString(xLabel, new Font("Arial", 10), Brushes.Black, width / 2 - 20, height - 20);
            g.DrawString(yLabel, new Font("Arial", 10), Brushes.Black, 5, height / 2 - 20);

            bmp.Save(outputPng, System.Drawing.Imaging.ImageFormat.Png);
        }
    }
}
