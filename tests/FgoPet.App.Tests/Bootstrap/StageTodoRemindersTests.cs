using System.IO;
using FgoPet.App.Stage;
using Xunit;

namespace FgoPet.App.Tests.Bootstrap;

public sealed class StageTodoRemindersTests
{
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
