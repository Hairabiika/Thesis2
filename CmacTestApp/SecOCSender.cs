using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Diagnostics; // <-- добави това


namespace Mag
{
    public class SecOCSender
    {
        private readonly IFreshnessValueProvider _fvp;
        private readonly IAuthenticator _auth;
        private readonly KeySchedule _keys;
        private readonly int _macLen;
        private readonly PduConfig[] _pdus;

        public SecOCSender(IFreshnessValueProvider fvp, IAuthenticator auth, KeySchedule keys, IEnumerable<PduConfig> pdus, int macLen = 8)
        { _fvp = fvp; _auth = auth; _keys = keys; _pdus = pdus.ToArray(); _macLen = macLen; }

        public SecOCMessage Generate(ushort channelId, params ushort[] destPdus)
        {
            if (destPdus == null || destPdus.Length == 0)
                throw new ArgumentException("No destination PDUs provided");

            byte[] payload = new byte[6];
            System.Security.Cryptography.RandomNumberGenerator.Fill(payload);

            ushort fvpPdu = destPdus[0];
            byte[] freshness = _fvp.RequestFreshness(fvpPdu);
            uint fresh32 = (uint)((freshness[0] << 8) | freshness[1]);
            int sessionIdx = _keys.SessionIndexForFreshness(fresh32);
            byte[] sessionKey = _keys.DeriveSessionKey(sessionIdx);

            // Include ALL destination PDUs in MAC
            using var stream = new MemoryStream();
            stream.Write(payload, 0, payload.Length);
            stream.Write(freshness, 0, freshness.Length);
            stream.WriteByte((byte)(channelId >> 8));
            stream.WriteByte((byte)(channelId & 0xFF));
            foreach (var pdu in destPdus.OrderBy(x => x)) // Sort for consistency
            {
                stream.WriteByte((byte)(pdu >> 8));
                stream.WriteByte((byte)(pdu & 0xFF));
            }

            byte[] input = stream.ToArray();

            // measure cmac generation time
            var sw = Stopwatch.StartNew();
            byte[] macFull = _auth.ComputeMac(sessionKey, input);
            sw.Stop();

            byte[] mac = CmacService.Truncate(macFull, _macLen);
            var msg = new SecOCMessage(channelId, destPdus.ToList(), payload, freshness, mac, sessionIdx)
            {
                CmacGenTimeMs = sw.Elapsed.TotalMilliseconds
            };

            return msg;
        }
    }
}
