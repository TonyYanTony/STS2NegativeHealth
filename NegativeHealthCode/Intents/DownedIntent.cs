using System;
using System.Collections;
using System.Reflection;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Entities.Intents;
using MegaCrit.Sts2.Core.Helpers;
using MegaCrit.Sts2.Core.MonsterMoves.Intents;

namespace NegativeHealth.NegativeHealthCode.Intents;

// Intent shown while an enemy is downed and waiting to self-destruct:
// the Doom power's grave icon instead of the stun swirl.
//
// NIntent draws the visible icon from the intent's ANIMATION frames
// (_intentSprite.Texture = _animationFrames[...]), not from SpritePath —
// SpritePath only feeds the hover tip, the particle texture and asset
// preloading. Animations resolve through IntentAnimData._data, a private
// registry keyed by animation name, so we register our own key whose single
// frame points at the doom sprite. The frame path is identical to the
// SpritePath-resolved path, so the preload covers it as well.
public class DownedIntent : StunIntent
{
    private const string AnimationName = "downed_grave";
    private const string GraveSpritePath = "atlases/power_atlas.sprites/doom_power.tres";

    static DownedIntent()
    {
        RegisterAnimation();
    }

    // No hover tip: the icon is a grave now, but the tooltip title comes
    // from a non-virtual loc lookup and would still read "Stun".
    public override bool HasIntentTip => false;

    protected override string SpritePath => GraveSpritePath;

    public override string GetAnimation(IEnumerable<Creature> targets, Creature owner)
    {
        return AnimationName;
    }

    private static void RegisterAnimation()
    {
        try
        {
            FieldInfo? dataField = typeof(IntentAnimData).GetField(
                "_data", BindingFlags.NonPublic | BindingFlags.Static);

            if (dataField?.GetValue(null) is IDictionary data && !data.Contains(AnimationName))
            {
                Type? frameType = typeof(IntentAnimData).GetNestedType(
                    "InternalData", BindingFlags.NonPublic);

                object? entry = frameType != null ? Activator.CreateInstance(frameType) : null;

                if (entry != null && frameType!.GetField("frames") is FieldInfo framesField)
                {
                    framesField.SetValue(
                        entry, new[] { ImageHelper.GetImagePath(GraveSpritePath) });
                    data.Add(AnimationName, entry);
                    MainFile.Logger.Info("Registered downed grave intent animation.");
                }
            }
        }
        catch (Exception ex)
        {
            MainFile.Logger.Info($"Failed to register downed intent animation: {ex}");
        }
    }
}
