using System;
using System.Collections.Generic;
using System.Linq;

namespace Mag
{
    public class SecOCMessageGenerator
    {
        private readonly SecOCSender _sender;
        private readonly Random _rng = new();
        private readonly ushort[] _allPdus;
        private readonly ushort[] _allChannels;

        public SecOCMessageGenerator(SecOCSender sender, IEnumerable<ushort> allPdus, IEnumerable<ushort> allChannels)
        {
            _sender = sender ?? throw new ArgumentNullException(nameof(sender));
            _allPdus = (allPdus ?? throw new ArgumentNullException(nameof(allPdus))).ToArray();
            _allChannels = (allChannels ?? throw new ArgumentNullException(nameof(allChannels))).ToArray();
        }

        // Map PDU -> Channel using the hundreds digit: 101 -> ch 1, 201 -> ch 2
        private static ushort ChannelOfPdu(ushort pduId) => (ushort)(pduId / 100);

        public List<SecOCMessage> GenerateBatch(int count)
        {
            var list = new List<SecOCMessage>(count);
            for (int i = 0; i < count; i++) list.Add(RandomMessage());
            return list;
        }

        public SecOCMessage RandomMessage()
        {
            if (_allChannels.Length == 0) throw new InvalidOperationException("No channels available.");
            if (_allPdus.Length == 0) throw new InvalidOperationException("No PDUs available.");

            // Only consider channels that actually have PDUs
            var validChannels = _allChannels
                .Where(ch => _allPdus.Any(p => ChannelOfPdu(p) == ch))
                .ToArray();
            if (validChannels.Length == 0)
                throw new InvalidOperationException("No channels with PDUs available.");

            // Pick a valid channel
            ushort ch = validChannels[_rng.Next(validChannels.Length)];

            // Get PDUs on that channel
            var pdusOnCh = _allPdus.Where(p => ChannelOfPdu(p) == ch).ToArray();

            // Pick first PDU
            ushort pdu1 = pdusOnCh[_rng.Next(pdusOnCh.Length)];

            // Optional second distinct PDU (35% chance) if available
            ushort[] dest;
            if (pdusOnCh.Length > 1 && _rng.NextDouble() < 0.35)
            {
                var others = pdusOnCh.Where(p => p != pdu1).ToArray();
                ushort pdu2 = others[_rng.Next(others.Length)];
                dest = new[] { pdu1, pdu2 };
            }
            else
            {
                dest = new[] { pdu1 };
            }

            return _sender.Generate(ch, dest);
        }

        public List<SecOCMessage> CreateReplaySet(List<SecOCMessage> source, double duplicateRate = 0.2)
        {
            var rng = new Random();
            var replay = new List<SecOCMessage>(source);
            int duplicates = (int)Math.Round(source.Count * duplicateRate);
            for (int i = 0; i < duplicates && source.Count > 0; i++)
            {
                var pick = source[rng.Next(source.Count)];
                replay.Add(new SecOCMessage(
                    pick.ChannelId,
                    pick.DestPdus.ToList(),
                    (byte[])pick.Payload.Clone(),
                    (byte[])pick.Freshness.Clone(),
                    (byte[])pick.Mac.Clone(),
                    pick.SessionIndex));
            }
            return replay.OrderBy(_ => rng.Next()).ToList();
        }
    }
}
