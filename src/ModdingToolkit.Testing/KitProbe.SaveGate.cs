using System;

namespace ModdingToolkit.Testing
{
    public static partial class KitProbe
    {
        /// <summary>
        /// The toolkit's startup gate with stubbed steps, so nothing quits: the redirect (or, with <paramref name="applyThrows"/>,
        /// a throw in its place), then a next step that throws as a broken Register() would.
        /// </summary>
        public static (bool ran, bool threw, bool told, bool quit) SaveGateProbe(bool applyThrows)
        {
            bool ran = false, threw = false, told = false, quit = false;
            try
            {
                SaveGate.Run(() => applyThrows ? throw new TypeLoadException("probe") : true, () => null,
                    _ => told = true, () => quit = true, () => { },
                    () => { ran = true; throw new TypeLoadException("probe"); });
            }
            catch (TypeLoadException) { threw = true; }
            return (ran, threw, told, quit);
        }
    }
}
