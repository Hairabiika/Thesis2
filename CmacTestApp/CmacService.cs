using Dorssel.Security.Cryptography;

namespace Mag
{
    public static class CmacService
    {
        public static byte[] ComputeAesCmac(byte[] key, byte[] data)
        {
            using var cmac = new AesCmac(key);
            return cmac.ComputeHash(data); // 16-byte CMAC
        }

        public static byte[] Truncate(byte[] fullMac, int bytes)
        {
            if (bytes <= 0 || bytes > fullMac.Length)
                throw new ArgumentOutOfRangeException(nameof(bytes));

            var outMac = new byte[bytes];
            Buffer.BlockCopy(fullMac, 0, outMac, 0, bytes); // copy "bytes" number of bytes to new variable outMac
            return outMac;
        }

        public static bool FixedTimeEquals(ReadOnlySpan<byte> a, ReadOnlySpan<byte> b) =>
            System.Security.Cryptography.CryptographicOperations.FixedTimeEquals(a, b);
    }
}
