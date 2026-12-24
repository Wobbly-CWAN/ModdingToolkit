// In its own file, without Unity or game types: the offline tests compile it (Net/MoveRules.cs uses it).
namespace ModdingToolkit
{
    /// <summary>May gain values.</summary>
    public enum ModCommandResult { Ran = 0, Refused, Unknown, TooFast, Failed }
}
