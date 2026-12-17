namespace MoonLeap.Core.Ui;

/// <summary>
/// What the Moon companion shows. Idle rests beside the pointer; Listening pulses with the voice; Thinking shimmers;
/// Working flies to the target with a trail; Paused is amber and still (MoonLeap paused, or waiting for a yes or no);
/// Error shakes once; Done settles.
/// </summary>
public enum CompanionState { Idle, Listening, Thinking, Working, Paused, Error, Done }
