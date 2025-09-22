namespace Mag
{
    public interface IAuthenticator
    {
        byte[] ComputeMac(byte[] key, byte[] data);
        bool FixedTimeEquals(byte[] a, byte[] b);
    }

    public class CmacAuthenticator : IAuthenticator
    {
        public byte[] ComputeMac(byte[] key, byte[] data) => CmacService.ComputeAesCmac(key, data);
        public bool FixedTimeEquals(byte[] a, byte[] b) => CmacService.FixedTimeEquals(a, b);
    }
}