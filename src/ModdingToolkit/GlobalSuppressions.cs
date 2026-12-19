// The Game Pass analyzer (WobblyCWAN.Sdk, CWAN006) flags field lookups by name on game types, and calls to helpers that do one.
// GameMembers is the toolkit's adapter for exactly that: its Game Pass build (Runtime/Il2Cpp/GameMembers.Il2Cpp.cs) finds the
// interop property of the same name, so its callers work on both editions.
[assembly: System.Diagnostics.CodeAnalysis.SuppressMessage("GamePass", "CWAN006:Field looked up by name", Scope = "type",
    Target = "~T:ModdingToolkit.GameMembers", Justification = "GameMembers finds the interop property on Game Pass")]
