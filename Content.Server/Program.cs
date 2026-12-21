using Robust.Server;

namespace Content.Server
{
    internal static class Program
    {
        // The integration runner and packaged host do not enter this standalone program.
        internal static bool UseLocalRockhillProfileByDefault { get; private set; }

        public static void Main(string[] args)
        {
#if DEBUG || !TOOLS
            UseLocalRockhillProfileByDefault = true;
#endif
            ContentStart.Start(args);
        }
    }
}
