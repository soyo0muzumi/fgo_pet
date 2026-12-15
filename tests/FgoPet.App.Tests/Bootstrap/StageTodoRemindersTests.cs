using System.IO;
using FgoPet.App.Stage;
using Xunit;

namespace FgoPet.App.Tests.Bootstrap;

public sealed class StageTodoRemindersTests
{
    [Fact]
    public void Paper_retries_do_not_replace_a_newer_reminder()
    {
        var root = Directory.CreateTempSubdirectory("fgo-reminder-version-");
        try
        {
            var reminders = new StageTodoReminders(root.FullName);
            var now = DateTimeOffset.UtcNow;
            var first = now.AddDays(1);
            var second = first.AddDays(1);
            Assert.True(reminders.SetIfUnchanged("fixture", null, first, now, out var conflict));
            Assert.False(conflict);
            Assert.True(reminders.SetIfUnchanged("fixture", null, first, now, out conflict));
            Assert.False(conflict);
            Assert.True(reminders.SetIfUnchanged("fixture", first, second, now, out conflict));
            Assert.False(reminders.SetIfUnchanged("fixture", first, null, now, out conflict));
            Assert.True(conflict);
            Assert.Equal(second, new StageTodoReminders(root.FullName).Read("fixture"));
            Assert.False(reminders.SetIfUnchanged("fixture", second, now.AddYears(3), now, out conflict));
            Assert.False(conflict);
            Assert.True(reminders.SetIfUnchanged("fixture", second, null, now, out conflict));
            Assert.Null(new StageTodoReminders(root.FullName).Read("fixture"));
        }
        finally { root.Delete(recursive: true); }
    }

    [Fact]
    public void Scheduled_reminder_survives_restart_and_is_removed_after_delivery()
    {
        var root = Directory.CreateTempSubdirectory("fgo-todo-reminder-");
        try
        {
            var now = new DateTimeOffset(2026, 12, 7, 9, 0, 0, TimeSpan.Zero);
            var when = now.AddMinutes(2);
            Assert.True(new StageTodoReminders(root.FullName).Set("fixture", when, now));
            var reminders = new StageTodoReminders(root.FullName);
            Assert.Equal(when, reminders.Read("fixture"));
            var notices = new List<string>();
            bool Notify(string title) { notices.Add(title); return true; }
            reminders.Dispatch(now, _ => "Synthetic task", Notify);
            Assert.Empty(notices);
            reminders.Dispatch(when, _ => "Synthetic task", Notify);
            Assert.Equal("Synthetic task", Assert.Single(notices));
            new StageTodoReminders(root.FullName).Dispatch(when, _ => "Synthetic task", Notify);
            Assert.Single(notices);

            var later = when.AddMinutes(5);
            Assert.True(new StageTodoReminders(root.FullName).Set("fixture-2", later, when));
            var delivered = new List<(string Id, string Title)>();
            new StageTodoReminders(root.FullName).Dispatch(later, id => "Task " + id, (id, title) =>
            {
                delivered.Add((id, title));
                return true;
            });
            Assert.Equal(("fixture-2", "Task fixture-2"), Assert.Single(delivered));
        }
        finally { root.Delete(recursive: true); }
    }
}
