using System;

namespace Mag
{
    public record ChannelConfig(ushort ChannelId, string Name);
    public record PduConfig(ushort PduId, string Name, ushort ChannelId, int MacLen = 8);
    public class SecOCMessage
    {
        public ushort ChannelId { get; }
        public List<ushort> DestPdus { get; }  // one or more destination PDU IDs (multicast)
        public byte[] Payload { get; }
        public byte[] Freshness { get; } // 2 bytes (BE)
        public byte[] Mac { get; }       // truncated CMAC
        public int SessionIndex { get; }
        public double CmacGenTimeMs { get; set; } = 0.0;
        public double CmacVerifyTimeMs { get; set; } = 0.0;
        public double LatencyMs { get; set; } = 0.0;

        public SecOCMessage(ushort channelId, List<ushort> destPdus, byte[] payload, byte[] freshness, byte[] mac, int sessionIndex)
        {
            ChannelId = channelId;
            DestPdus = destPdus;
            Payload = payload ?? throw new ArgumentNullException(nameof(payload));
            Freshness = freshness ?? throw new ArgumentNullException(nameof(freshness));
            Mac = mac ?? throw new ArgumentNullException(nameof(mac));
            SessionIndex = sessionIndex;
        }

        public override string ToString()
            => $"CH:{ChannelId} PDUs:[{string.Join(',', DestPdus)}] " +
               $"{BitConverter.ToString(Payload).Replace("-", "")}," +
               $"{BitConverter.ToString(Freshness).Replace("-", "")}," +
               $"{BitConverter.ToString(Mac).Replace("-", "")},SI={SessionIndex}";
    }
}