namespace EDNexus.App.ViewModels;

/// <summary>Every player-facing string on the Ground Targets card, in one place so it can be translated without touching the logic.</summary>
public static class GroundTargetsText
{
    public const string Title = "GROUND TARGETS";
    public const string Empty = "Mark where you stand, or add coordinates you noted, and this card gives the bearing and distance to them.";

    public const string MarkHere = "Mark here";
    public const string MarkHereTip = "Save your current position as a target";
    public const string Add = "Add…";
    public const string AddTip = "Type or paste coordinates";

    public const string Coordinates = "COORDINATES";
    public const string CoordinatesPlaceholder = "e.g. -12.5042, 48.2210 or 12.5 S 48.2 E";
    public const string Name = "NAME";
    public const string NamePlaceholder = "Optional";
    public const string Body = "BODY";
    public const string BodyPlaceholder = "Full name, e.g. Synuefe XR-H d11-102 1 b";
    public const string Save = "Save";
    public const string Cancel = "Cancel";

    public const string TrackTip = "Track this target";
    public const string TrackedTip = "Tracked: on the compass, with an arrival cue";
    public const string More = "More actions for this target";
    public const string Track = "Track";
    public const string StopTracking = "Stop tracking";
    public const string Edit = "Edit…";
    public const string Copy = "Copy coordinates";
    public const string Delete = "Delete target";
    public const string DeletedFormat = "Deleted {0}";
    public const string Undo = "Undo";

    public const string BadCoordinates = "Enter a latitude and a longitude in degrees, such as -12.5042, 48.2210. Use a point for decimals.";
    public const string NeedBody = "Enter the name of the body these coordinates are on.";
    public const string SaveFailed = "Targets could not be saved to disk; they will be lost when EDNexus closes.";

    public const string Reached = "Reached";
    public const string NoRadius = "Distance unknown: scan the body for its size";
    public const string Ahead = "straight ahead";
    public const string Behind = "behind you";
    public const string LeftFormat = "{0:0}° to the left";
    public const string RightFormat = "{0:0}° to the right";
    public const string BearingFormat = "bearing {0}°";
    public const string OnBodyFormat = "On {0}";
    public const string SummaryNone = "No ground targets yet";
    public const string SummaryFormat = "Saved targets: {0}, none tracked";
}
