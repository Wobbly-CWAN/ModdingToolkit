using System;
using System.Collections.Generic;
using ModdingToolkit;
using Xunit;

namespace NetLayerTests
{
    public class SaveGateTests
    {
        private readonly List<string> steps = new List<string>();

        private void Run(Func<bool> apply, Action<string> tell = null, Action quit = null, Action rest = null)
            => SaveGate.Run(() => { steps.Add("apply"); return apply(); }, () => "why",
                tell ?? (r => steps.Add("tell " + r.Split('\n')[0])),
                quit ?? (() => steps.Add("quit")),
                () => steps.Add("kill"),
                rest ?? (() => steps.Add("rest")));

        [Fact]
        public void TheRestRunsAfterTheRedirect()
        {
            Run(() => true);
            Assert.Equal(new[] { "apply", "rest" }, steps);
        }

        [Fact]
        public void AThrowingRegisterComesAfterTheRedirect()
        {
            Assert.Throws<TypeLoadException>(() => Run(() => true, rest: () => throw new TypeLoadException("register")));
            Assert.Equal(new[] { "apply" }, steps);
        }

        [Fact]
        public void AFailedRedirectTellsAndQuits()
        {
            Run(() => false);
            Assert.Equal(new[] { "apply", "tell why", "quit" }, steps);
        }

        [Fact]
        public void AThrowingRedirectTellsAndQuits()
        {
            Run(() => throw new TypeLoadException("boom"), r => steps.Add(r.Contains("boom") ? "tell boom" : r));
            Assert.Equal(new[] { "apply", "tell boom", "quit" }, steps);
        }

        [Fact]
        public void AThrowingMessageStillQuits()
        {
            Run(() => false, tell: _ => throw new InvalidOperationException());
            Assert.Equal(new[] { "apply", "quit" }, steps);
        }

        [Fact]
        public void AThrowingQuitKills()
        {
            Run(() => false, quit: () => throw new MissingMethodException());
            Assert.Equal(new[] { "apply", "tell why", "kill" }, steps);
        }
    }
}
