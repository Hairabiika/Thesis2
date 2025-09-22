namespace Mag
{
    [Flags]
    public enum VerificationStatus
    {
        Ok = 0,
        MacMismatch = 1,
        StaleFreshness = 2,
        NotSynchronized = 4,
        SecurityOff = 8
    }
}
