// Game Pass: the save's contents aren't read (run 1 does that on Steam).
using System;
using System.Collections.Generic;

namespace ToolkitSelfTest
{
    public partial class SelfTest
    {
        private static Dictionary<string, string> SaveContents090() => null;

        private static DateTime? SlotInfoWritten090() => null;

        private void KeepSlot090(string name) { }

        private string SlotPicture090(string when)
        {
            Info($"empty: slot picture {when}: not read on Game Pass");
            return null;
        }
    }
}
