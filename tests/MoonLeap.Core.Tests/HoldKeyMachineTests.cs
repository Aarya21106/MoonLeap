using MoonLeap.Core.Input;

namespace MoonLeap.Core.Tests;

public class HoldKeyMachineTests
{
    private const uint VkE = 0x45, VkCtrl = 0xA2, VkShift = 0xA0, VkTab = 0x09;

    private static ChordSignal Feed(HoldKeyMachine m, HoldKey k, bool down, uint vk = 0) => m.Process(k, down, vk).Signal;

    [Fact]
    public void HoldingRightAltStartsAndReleasingEnds()
    {
        var m = new HoldKeyMachine();
        var r = m.Process(HoldKey.RightAlt, true);
        Assert.Equal(ChordSignal.Started, r.Signal);
        Assert.True(r.InjectMask);
        Assert.True(m.IsActive);
        var up = m.Process(HoldKey.RightAlt, false);
        Assert.Equal(ChordSignal.Released, up.Signal);
        Assert.False(up.InjectMask);
        Assert.False(m.IsActive);
    }

    [Fact]
    public void AutoRepeatDownsDoNothing()
    {
        var m = new HoldKeyMachine();
        Assert.Equal(ChordSignal.Started, Feed(m, HoldKey.RightAlt, true));
        for (int i = 0; i < 5; i++)
        {
            var r = m.Process(HoldKey.RightAlt, true);
            Assert.Equal(ChordSignal.None, r.Signal);
            Assert.False(r.InjectMask);
        }
        Assert.True(m.IsActive);
        Assert.Equal(ChordSignal.Released, Feed(m, HoldKey.RightAlt, false));
    }

    [Fact]
    public void AltGrTypingAbortsAndDoesNotRestartUntilRelease()
    {
        var m = new HoldKeyMachine();
        Assert.Equal(ChordSignal.Started, Feed(m, HoldKey.RightAlt, true));
        Assert.Equal(ChordSignal.Aborted, Feed(m, HoldKey.Other, true, VkE)); // AltGr+E = €
        Assert.False(m.IsActive);
        Assert.Equal(ChordSignal.None, Feed(m, HoldKey.Other, false, VkE));
        Assert.Equal(ChordSignal.None, Feed(m, HoldKey.RightAlt, true)); // repeat while still held
        Assert.Equal(ChordSignal.None, Feed(m, HoldKey.Other, true, VkE)); // typing more € signs
        Assert.Equal(ChordSignal.None, Feed(m, HoldKey.Other, false, VkE));
        Assert.Equal(ChordSignal.None, Feed(m, HoldKey.RightAlt, false));
        Assert.False(m.IsActive);
    }

    [Fact]
    public void AutoRepeatOfAnotherKeyWhileActiveStillAborts()
    {
        var m = new HoldKeyMachine();
        Feed(m, HoldKey.Other, true, VkE);
        Feed(m, HoldKey.Other, false, VkE);
        Assert.Equal(ChordSignal.Started, Feed(m, HoldKey.RightAlt, true));
        Assert.Equal(ChordSignal.Aborted, Feed(m, HoldKey.Other, true, VkTab));
        Assert.Equal(ChordSignal.None, Feed(m, HoldKey.Other, true, VkTab));
    }

    [Fact]
    public void CtrlHeldBeforeRightAltDoesNotStart()
    {
        var m = new HoldKeyMachine();
        Assert.Equal(ChordSignal.None, Feed(m, HoldKey.Other, true, VkCtrl));
        Assert.Equal(ChordSignal.None, Feed(m, HoldKey.RightAlt, true));
        Assert.False(m.IsActive);
        Assert.Equal(ChordSignal.None, Feed(m, HoldKey.Other, false, VkCtrl));
        Assert.Equal(ChordSignal.None, Feed(m, HoldKey.RightAlt, true)); // repeat: still tainted
        Assert.False(m.IsActive);
        Assert.Equal(ChordSignal.None, Feed(m, HoldKey.RightAlt, false));
    }

    [Fact]
    public void AfterATaintedPressTheNextPressWorks()
    {
        var m = new HoldKeyMachine();
        Feed(m, HoldKey.RightAlt, true);
        Feed(m, HoldKey.Other, true, VkE);
        Feed(m, HoldKey.Other, false, VkE);
        Feed(m, HoldKey.RightAlt, false);
        Assert.Equal(ChordSignal.Started, Feed(m, HoldKey.RightAlt, true));
        Assert.Equal(ChordSignal.Released, Feed(m, HoldKey.RightAlt, false));

        Feed(m, HoldKey.Other, true, VkCtrl);
        Feed(m, HoldKey.RightAlt, true);
        Feed(m, HoldKey.RightAlt, false);
        Feed(m, HoldKey.Other, false, VkCtrl);
        Assert.Equal(ChordSignal.Started, Feed(m, HoldKey.RightAlt, true));
    }

    [Fact]
    public void OtherKeyUpNeverSignals()
    {
        var m = new HoldKeyMachine();
        Assert.Equal(ChordSignal.None, Feed(m, HoldKey.Other, false, VkE)); // up without a down
        Assert.Equal(ChordSignal.Started, Feed(m, HoldKey.RightAlt, true));
        Assert.Equal(ChordSignal.None, Feed(m, HoldKey.Other, false, VkShift)); // held from before we saw it
        Assert.True(m.IsActive);
        Assert.Equal(ChordSignal.Released, Feed(m, HoldKey.RightAlt, false));
    }

    [Fact]
    public void IgnoredEventsChangeNothing()
    {
        var m = new HoldKeyMachine();
        Assert.Equal(ChordSignal.None, Feed(m, HoldKey.Ignore, true, VkCtrl)); // the fake LCtrl of AltGr
        Assert.Equal(ChordSignal.Started, Feed(m, HoldKey.RightAlt, true));
        Assert.Equal(ChordSignal.None, Feed(m, HoldKey.Ignore, true, VkCtrl));
        Assert.Equal(ChordSignal.None, Feed(m, HoldKey.Ignore, false, VkCtrl));
        Assert.True(m.IsActive);
        Assert.Equal(ChordSignal.Released, Feed(m, HoldKey.RightAlt, false));
    }

    [Fact]
    public void ShiftHeldThenReleasedBeforeRightAltStartsFine()
    {
        var m = new HoldKeyMachine();
        Feed(m, HoldKey.Other, true, VkShift);
        Feed(m, HoldKey.Other, true, VkShift); // auto-repeat
        Feed(m, HoldKey.Other, false, VkShift);
        Assert.Equal(ChordSignal.Started, Feed(m, HoldKey.RightAlt, true));
    }

    [Fact]
    public void OnlyTheReleasedKeyStopsCountingAsHeld()
    {
        var m = new HoldKeyMachine();
        Feed(m, HoldKey.Other, true, VkShift);
        Feed(m, HoldKey.Other, true, VkCtrl);
        Feed(m, HoldKey.Other, false, VkShift);
        Assert.Equal(ChordSignal.None, Feed(m, HoldKey.RightAlt, true)); // Ctrl still down
        Feed(m, HoldKey.RightAlt, false);
        Feed(m, HoldKey.Other, false, VkCtrl);
        Assert.Equal(ChordSignal.Started, Feed(m, HoldKey.RightAlt, true));
    }

    [Fact]
    public void RightAltUpWhenIdleIsNothing()
    {
        var m = new HoldKeyMachine();
        Assert.Equal(ChordSignal.None, Feed(m, HoldKey.RightAlt, false));
        Assert.False(m.IsActive);
    }

    [Fact]
    public void A_missed_key_up_is_forgotten_once_the_real_state_says_it_is_up()
    {
        var m = new HoldKeyMachine();
        m.Process(HoldKey.Other, true, 0x41); // its key-up never arrives
        Assert.Equal(ChordSignal.None, m.Process(HoldKey.RightAlt, true, 0xA5).Signal);
        m.Process(HoldKey.RightAlt, false, 0xA5);
        m.ForgetReleased(_ => false);
        Assert.Equal(ChordSignal.Started, m.Process(HoldKey.RightAlt, true, 0xA5).Signal);
    }
}
