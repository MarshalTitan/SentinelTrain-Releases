using AutoHuntTrain.Core.Feed;
using AutoHuntTrain.Core.Localization;
using Glasswork.Backend;

namespace AutoHuntTrain.Windows.Sections.Config;

internal static class NotificationSettings
{
    private const int SoundEffectStep = 1;

    private static ValueText soundText;

    public static void Draw(Configuration configuration)
    {
        if (Gw.BeginSection(Loc.T(L.Notify.SettingsGroup), Loc.T(L.Notify.HuntAlertsNote)))
        {
            var openWindow = configuration.NotifyOpenWindow;
            if (SettingsControls.ToggleRow(Loc.T(L.Notify.OpenWindow), Loc.T(L.Notify.OpenWindowHelp), "##aht_notify_openwindow", ref openWindow))
            {
                configuration.NotifyOpenWindow = openWindow;
                configuration.SaveDebounced();
            }

            var flash = configuration.NotifyFlashTaskbar;
            if (SettingsControls.ToggleRow(Loc.T(L.Notify.FlashTaskbar), Loc.T(L.Notify.FlashTaskbarHelp), "##aht_notify_flash", ref flash))
            {
                configuration.NotifyFlashTaskbar = flash;
                configuration.SaveDebounced();
            }

            var chat = configuration.ChatAlert;
            if (SettingsControls.ToggleRow(Loc.T(L.Notify.ChatAlert), Loc.T(L.Notify.ChatAlertHelp), "##aht_notify_chat", ref chat))
            {
                configuration.ChatAlert = chat;
                configuration.SaveDebounced();
            }

            var sound = configuration.ChatAlertSound;
            if (SettingsControls.ToggleRow(Loc.T(L.Notify.ChatSound), Loc.T(L.Notify.ChatSoundHelp), "##aht_notify_chat_sound", ref sound))
            {
                configuration.ChatAlertSound = sound;
                configuration.SaveDebounced();
            }

            using (var effect = Motion.PushSection("##aht_notify_chat_sound_effect", configuration.ChatAlertSound))
            {
                if (effect is not null)
                {
                    DrawSoundStepper(configuration);
                }
            }

            DrawTestRow();
        }

        Gw.EndSection();
    }

    private static void DrawSoundStepper(Configuration configuration)
    {
        var effect = configuration.ChatAlertSoundEffect;
        if (!SettingsControls.StepperRow(Loc.T(L.Notify.ChatSoundEffect), soundText.For(effect, Loc.T(L.Notify.SoundFormat)), Loc.T(L.Notify.ChatSoundEffectHelp),
                "##aht_notify_sound_effect", ref effect, TrainChatAlert.MinimumSoundEffect, TrainChatAlert.MaximumSoundEffect, SoundEffectStep))
        {
            return;
        }

        configuration.ChatAlertSoundEffect = effect;
        configuration.SaveDebounced();
        TrainChatAlert.PlaySound(effect);
    }

    private static void DrawTestRow()
    {
        Gw.BeginRow(Loc.T(L.Notify.Test), default, "##aht_notify_test");
        var clicked = Gw.Button(Loc.T(L.Notify.TestButton), ButtonStyle.Tinted, ButtonSize.Small, default, 0f, Styling.ToGlasswork(Styling.AccentAmber));
        Gw.Tooltip(Loc.T(L.Notify.TestHelp));
        Gw.EndRow();
        if (clicked)
        {
            Plugin.Instance.Notifier.Test();
        }
    }
}
