namespace ModdingToolkit
{
    /// <summary>Which executable the game was started from.</summary>
    public enum BuildFlavour
    {
        Unknown = 0,
        /// <summary>"Wobbly Life.exe" with the Wobbly Life_Data folder.</summary>
        Steam = 1,
        /// <summary>"Wobbly Life_EOS.exe" with the Wobbly Life_EOS_Data folder (Epic Online Services).</summary>
        Eos = 2,
    }
}
