using System;
using ModdingToolkit;
using UnityEngine;
using Xunit;

public class KeyCapsTests
{
    [Theory]
    [InlineData(KeyCode.Z, "Z")]
    [InlineData(KeyCode.Alpha7, "7")]
    [InlineData(KeyCode.Keypad1, "Num 1")]
    [InlineData(KeyCode.Return, "Enter")]
    [InlineData(KeyCode.KeypadEnter, "Enter")]
    [InlineData(KeyCode.Escape, "Esc")]
    [InlineData(KeyCode.RightControl, "Ctrl")]
    [InlineData(KeyCode.LeftShift, "Shift")]
    [InlineData(KeyCode.RightAlt, "Alt")]
    [InlineData(KeyCode.UpArrow, "Up")]
    [InlineData(KeyCode.PageDown, "PgDn")]
    [InlineData(KeyCode.Delete, "Del")]
    [InlineData(KeyCode.Space, "Space")]
    [InlineData(KeyCode.Backspace, "Backspace")]
    [InlineData(KeyCode.Tab, "Tab")]
    [InlineData(KeyCode.Backslash, "\\")]
    [InlineData(KeyCode.LeftBracket, "[")]
    [InlineData(KeyCode.F5, "F5")]
    public void Table(KeyCode key, string text) => Assert.Equal(text, KeyCaps.Text(key));

    [Fact]
    public void MouseButtonsHaveAPictureAndNoText()
    {
        foreach (var k in new[] { KeyCode.Mouse0, KeyCode.Mouse1, KeyCode.Mouse2 })
        {
            Assert.Null(KeyCaps.Text(k));
            Assert.NotNull(KeyCaps.Picture(k));
        }
    }

    [Fact]
    public void EveryKeyBelowTheMouseHasText()
    {
        foreach (KeyCode k in Enum.GetValues(typeof(KeyCode)))
            if (k < KeyCode.Mouse0) Assert.False(string.IsNullOrEmpty(KeyCaps.Text(k)), k.ToString());
    }
}
