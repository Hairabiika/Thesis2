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
    public class KeySchedule
    {
        private readonly byte[] _masterKey;
        private readonly int _rotateEvery;
        private readonly HMACSHA256 _kdf;
        private int _currentSessionIndex = -1;

        public KeySchedule(byte[] masterKey, int rotateEvery)
        {
            _masterKey = masterKey;
            _rotateEvery = rotateEvery;
            _kdf = new HMACSHA256(_masterKey);
            _currentSessionIndex = -1;
        }

        public int SessionIndexForFreshness(uint freshnessCounter)
        {
            int newIndex = (int)(freshnessCounter / (uint)_rotateEvery);
            if (newIndex > _currentSessionIndex)
            {
                _currentSessionIndex = newIndex;
            }
            return _currentSessionIndex;
        }

        public byte[] DeriveSessionKey(int sessionIndex)
        {
            var label = Encoding.UTF8.GetBytes($"SECOC|{sessionIndex}");
            var full = _kdf.ComputeHash(label);
            var sk = new byte[16];
            Buffer.BlockCopy(full, 0, sk, 0, 16);
            return sk;
        }
    }
}