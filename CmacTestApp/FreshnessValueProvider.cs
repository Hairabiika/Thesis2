using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Windows.Forms;

namespace Mag
{
    // AUTOSAR-style FVP (Freshness Value Provider)
    public interface IFreshnessValueProvider
    {
        // Returns a 2-byte BE freshness for the given PDU.
        byte[] RequestFreshness(ushort pduId);
    }

    // Simple in-process FVP that maintains per-PDU 16-bit rolling counters.
    public class FreshnessValueProvider : IFreshnessValueProvider
    {
        private readonly ConcurrentDictionary<ushort, uint> _counters = new();
        private const uint Modulus = 1u << 16; // 16-bit freshness

        public byte[] RequestFreshness(ushort pduId)
        {
            uint next = _counters.AddOrUpdate(pduId, 1u, (_, cur) => (cur + 1) % Modulus); //if pduId exists in the dictionary adds it and gives next=1, of not - next+=1
            if (next == 0) next = 1; // avoid 0 for demo
            var freshness = BitConverter.GetBytes(next);
            if (BitConverter.IsLittleEndian) Array.Reverse(freshness);
            return new[] { freshness[2], freshness[3] }; // low 16 bits BE
        }
    }
    
}