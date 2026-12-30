/*
 * Module Name
 *
 *      MaintenanceRulesFacts.cs
 *
 * Reference
 *
 *      docs/architecture/logbook/maintenance.md section 6
 *      docs/architecture/logbook/maintenance.md section 8
 *      docs/architecture/logbook/maintenance.md section 11
 *
 * Abstract
 *
 *      The next job, overdue and due soon, the limits and the meter readings,
 *      each at its boundary, with the boat's calendar and not UTC's.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Collections.Generic;
using System.Linq;
using NashaLib.Common;
using NashaLib.Logbook;
using Xunit;

namespace NashaLib.Tests;

public sealed class MaintenanceRulesFacts
{
    private static readonly TimeZoneInfo _boat =
        TimeZoneInfo.FindSystemTimeZoneById("America/New_York");

    // Friday 12 March 2027, 15:00 UTC: 10:00 EST, three days after the clocks
    // went forward is not yet true; they go forward on the 14th.
    private static readonly DateTimeOffset _now = new(
        2027,
        3,
        12,
        15,
        0,
        0,
        TimeSpan.Zero
    );

    private static readonly AuditStamp _stamp = new(
        "navin",
        _now,
        "navin",
        _now
    );

    private static BoatCalendar CalendarAt(DateTimeOffset now) =>
        new(_boat, now);

    private static DateTimeOffset BoatNoon(int year, int month, int day) =>
        new DateTimeOffset(
            new DateTime(year, month, day, 12, 0, 0),
            _boat.GetUtcOffset(new DateTime(year, month, day, 12, 0, 0))
        ).ToUniversalTime();

    private static Project Job(
        ProjectStatus status = ProjectStatus.Planned,
        DateTimeOffset? due = null,
        DateTimeOffset? completed = null,
        Func<MaintenanceInfo, MaintenanceInfo>? info = null
    ) =>
        new(
            "00000000000000000000000000000001",
            "nasha",
            "Port engine oil and filter",
            "Description that stays",
            "Engines",
            ProjectPriority.High,
            status,
            null,
            null,
            completed,
            due,
            new ProjectMoney(100m),
            _stamp
        )
        {
            Kind = ProjectKind.Maintenance,
            AssignedTo = "person-1",
            Maintenance = (info ?? (value => value))(
                new MaintenanceInfo("series-1")
            ),
        };

    private static ProjectTask Task(string id, ProjectTaskStatus status) =>
        new(
            id,
            "nasha",
            "00000000000000000000000000000001",
            $"Task {id}",
            status,
            _now,
            "person-2",
            "A note",
            _stamp
        );

    private static int _ids;

    private static string NewId() => $"new-{++_ids}";

    private static NextJobPlan? Next(Project job, params ProjectTask[] tasks) =>
        MaintenanceRules.NextJob(job, tasks, NewId, _now, _boat);

    // ---- the next job

    [Fact]
    public void CompletingCountsRepeatDaysFromTheDateDoneOnTheBoatsCalendar()
    {
        // 1 March noon EST plus 14 days is 15 March noon EDT: the clocks went
        // forward on the 14th, so noon is 16:00 UTC, not 17:00.
        Project job = Job(
            ProjectStatus.Complete,
            due: BoatNoon(2027, 2, 20),
            completed: BoatNoon(2027, 3, 1),
            info: value => value with { RepeatDays = 14 }
        );

        NextJobPlan? next = Next(job);

        Assert.Equal(BoatNoon(2027, 3, 15), next!.Job.DueDate);
        Assert.Equal(
            new DateTimeOffset(2027, 3, 15, 16, 0, 0, TimeSpan.Zero),
            next.Job.DueDate
        );
    }

    [Fact]
    public void SkippingCountsFromTheJobsOwnDueDateSoASkipNeverPushesTheNext()
    {
        Project job = Job(
            ProjectStatus.Cancelled,
            due: BoatNoon(2027, 3, 1),
            completed: BoatNoon(2027, 3, 10),
            info: value => value with { RepeatDays = 30 }
        );

        Assert.Equal(BoatNoon(2027, 3, 31), Next(job)!.Job.DueDate);
    }

    [Fact]
    public void ACompletionWithNoDateDoneCountsFromNow()
    {
        Project job = Job(ProjectStatus.Complete, info: value =>
            value with
            {
                RepeatDays = 10,
            }
        );

        Assert.Equal(
            BoatNoon(2027, 3, 22) - TimeSpan.FromHours(2),
            Next(job)!.Job.DueDate
        );
    }

    [Fact]
    public void ANextJobIsPlannedWithTheRuleCopiedAndNothingElseCarriedOver()
    {
        Project job = Job(
            ProjectStatus.Complete,
            due: BoatNoon(2027, 3, 1),
            completed: BoatNoon(2027, 3, 2),
            info: value =>
                value with
                {
                    RepeatDays = 365,
                    RemindDays = 21,
                    MeterId = "Port engine hours",
                    RepeatUsage = 250,
                    RemindUsage = 25,
                    DueReading = 4000,
                    DoneReading = 4120.5m,
                }
        ) with
        {
            StartDate = BoatNoon(2027, 2, 1),
            BlockedReason = null,
        };

        NextJobPlan? plan = Next(job);

        Project next = plan!.Job;
        Assert.NotEqual(job.Id, next.Id);
        Assert.Equal(ProjectStatus.Planned, next.Status);
        Assert.Equal(ProjectKind.Maintenance, next.Kind);
        Assert.Equal(job.VesselId, next.VesselId);
        Assert.Equal(job.Title, next.Title);
        Assert.Equal(job.Category, next.Category);
        Assert.Equal(job.Priority, next.Priority);
        Assert.Equal(job.AssignedTo, next.AssignedTo);
        Assert.Null(next.Description);
        Assert.Null(next.Money);
        Assert.Null(next.StartDate);
        Assert.Null(next.CompletedDate);
        Assert.Null(next.BlockedReason);
        Assert.Equal("series-1", next.Maintenance!.SeriesId);
        Assert.Equal(365, next.Maintenance.RepeatDays);
        Assert.Equal(21, next.Maintenance.RemindDays);
        Assert.Equal("Port engine hours", next.Maintenance.MeterId);
        Assert.Equal(250m, next.Maintenance.RepeatUsage);
        Assert.Equal(25m, next.Maintenance.RemindUsage);
        Assert.Equal(4370.5m, next.Maintenance.DueReading);
        Assert.Null(next.Maintenance.DoneReading);
        Assert.Equal(_now, next.Stamp.CreatedAt);
        Assert.Equal("navin", next.Stamp.CreatedBy);
    }

    [Fact]
    public void TheNextJobsTasksAreUncheckedCopiesWithNewIds()
    {
        Project job = Job(
            ProjectStatus.Complete,
            completed: BoatNoon(2027, 3, 2),
            info: value => value with { RepeatDays = 365 }
        );

        NextJobPlan? plan = Next(
            job,
            Task("b", ProjectTaskStatus.Done),
            Task("a", ProjectTaskStatus.InProgress)
        );

        Assert.Equal(["Task a", "Task b"], plan!.Tasks.Select(t => t.Name));
        Assert.All(plan.Tasks, task =>
        {
            Assert.Equal(ProjectTaskStatus.ToDo, task.Status);
            Assert.Equal(plan.Job.Id, task.ProjectId);
            Assert.Null(task.DueDate);
            Assert.Equal("person-2", task.AssignedTo);
            Assert.Equal("A note", task.Notes);
            Assert.StartsWith("new-", task.Id, StringComparison.Ordinal);
        });
        Assert.Equal(
            plan.Tasks.Count,
            plan.Tasks.Select(task => task.Id).Distinct().Count()
        );
    }

    [Fact]
    public void ACompletionAddsRepeatUsageToTheReadingDone()
    {
        Project job = Job(
            ProjectStatus.Complete,
            completed: BoatNoon(2027, 3, 2),
            info: value =>
                value with
                {
                    MeterId = "Gen",
                    RepeatUsage = 250,
                    DueReading = 4000,
                    DoneReading = 4120.5m,
                }
        );

        NextJobPlan? plan = Next(job);

        Assert.Equal(4370.5m, plan!.Job.Maintenance!.DueReading);
        Assert.Null(plan.Job.DueDate);
    }

    [Fact]
    public void ASkipAddsRepeatUsageToTheJobsOwnDueReading()
    {
        Project job = Job(ProjectStatus.Cancelled, info: value =>
            value with
            {
                MeterId = "Gen",
                RepeatUsage = 250,
                DueReading = 4000,
                DoneReading = 4120.5m,
            }
        );

        Assert.Equal(4250m, Next(job)!.Job.Maintenance!.DueReading);
    }

    [Fact]
    public void BothRulesGiveBothNextValues()
    {
        Project job = Job(
            ProjectStatus.Complete,
            completed: BoatNoon(2027, 3, 2),
            info: value =>
                value with
                {
                    RepeatDays = 365,
                    MeterId = "Gen",
                    RepeatUsage = 250,
                    DoneReading = 100,
                }
        );

        NextJobPlan? plan = Next(job);

        Assert.Equal(BoatNoon(2028, 3, 1), plan!.Job.DueDate);
        Assert.Equal(350m, plan.Job.Maintenance!.DueReading);
    }

    [Fact]
    public void NoRepeatRuleAnOpenJobAndAProjectCreateNothing()
    {
        Assert.Null(Next(Job(ProjectStatus.Complete)));
        Assert.Null(Next(Job(ProjectStatus.Cancelled)));
        Assert.Null(
            Next(
                Job(ProjectStatus.Active, info: value =>
                    value with
                    {
                        RepeatDays = 5,
                    }
                )
            )
        );
        Assert.Null(
            Next(
                Job(ProjectStatus.Complete, info: value =>
                    value with
                    {
                        RepeatDays = 5,
                    }
                ) with
                {
                    Kind = ProjectKind.Project,
                    Maintenance = null,
                }
            )
        );
    }

    [Theory]
    [InlineData(ProjectStatus.Planned, ProjectStatus.Complete, true)]
    [InlineData(ProjectStatus.Active, ProjectStatus.Cancelled, true)]
    [InlineData(ProjectStatus.Blocked, ProjectStatus.Complete, true)]
    [InlineData(ProjectStatus.Complete, ProjectStatus.Complete, false)]
    [InlineData(ProjectStatus.Complete, ProjectStatus.Cancelled, false)]
    [InlineData(ProjectStatus.Complete, ProjectStatus.Active, false)]
    [InlineData(ProjectStatus.Planned, ProjectStatus.Active, false)]
    public void OnlyAnOpenJobBecomingClosedIsATransition(
        ProjectStatus from,
        ProjectStatus to,
        bool expected
    )
    {
        Assert.Equal(
            expected,
            MaintenanceRules.IsTransition(Job(from), Job(to))
        );
        Assert.False(
            MaintenanceRules.IsTransition(
                Job(from) with
                {
                    Kind = ProjectKind.Project,
                },
                Job(to) with
                {
                    Kind = ProjectKind.Project,
                }
            )
        );
    }

    // ---- overdue and due soon

    private static MaintenanceState State(
        Project job,
        decimal? reading = null,
        DateTimeOffset? now = null,
        int defaultRemindDays = 14
    ) =>
        MaintenanceRules.StateOf(
            job,
            reading,
            CalendarAt(now ?? _now),
            defaultRemindDays
        );

    [Fact]
    public void ADueTodayJobIsDueSoonAndNotOverdueUntilItsDayHasPassed()
    {
        Project today = Job(due: BoatNoon(2027, 3, 12));
        Project yesterday = Job(due: BoatNoon(2027, 3, 11));

        Assert.Equal(new MaintenanceState(false, true), State(today));
        Assert.Equal(new MaintenanceState(true, false), State(yesterday));
    }

    [Fact]
    public void TheBoatsMidnightTurnsADayOverNotUtcs()
    {
        // 02:00 UTC on the 13th is 21:00 on the 12th aboard.
        DateTimeOffset lateAboard = new(2027, 3, 13, 2, 0, 0, TimeSpan.Zero);
        // 05:00 UTC on the 13th is five minutes past midnight aboard.
        DateTimeOffset justAfter = new(2027, 3, 13, 5, 5, 0, TimeSpan.Zero);
        Project due = Job(due: BoatNoon(2027, 3, 12));

        Assert.False(State(due, now: lateAboard).Overdue);
        Assert.True(State(due, now: justAfter).Overdue);
    }

    [Fact]
    public void DueSoonStartsExactlyRemindDaysBeforeTheDueDay()
    {
        Project inside = Job(due: BoatNoon(2027, 3, 26));
        Project oneBefore = Job(due: BoatNoon(2027, 3, 27));

        Assert.True(State(inside).DueSoon);
        Assert.False(State(oneBefore).DueSoon);
        Assert.False(State(oneBefore).Overdue);
    }

    [Fact]
    public void AJobsOwnRemindDaysOverrideTheDefault()
    {
        Project job = Job(due: BoatNoon(2027, 3, 15), info: value =>
            value with
            {
                RemindDays = 3,
            }
        );
        Project beyond = Job(due: BoatNoon(2027, 3, 16), info: value =>
            value with
            {
                RemindDays = 3,
            }
        );

        Assert.True(State(job, defaultRemindDays: 1).DueSoon);
        Assert.False(State(beyond, defaultRemindDays: 30).DueSoon);
    }

    [Theory]
    [InlineData(ProjectStatus.Planned)]
    [InlineData(ProjectStatus.Active)]
    [InlineData(ProjectStatus.Blocked)]
    public void EveryOpenStatusCanBeOverdue(ProjectStatus status) =>
        Assert.True(State(Job(status, due: BoatNoon(2027, 3, 1))).Overdue);

    [Theory]
    [InlineData(ProjectStatus.Complete)]
    [InlineData(ProjectStatus.Cancelled)]
    public void AClosedJobIsNeverOverdueOrDueSoon(ProjectStatus status) =>
        Assert.Equal(
            new MaintenanceState(false, false),
            State(Job(status, due: BoatNoon(2027, 3, 1)))
        );

    [Fact]
    public void AJobWithNoDueDateAndNoMeterIsNeitherOverdueNorDueSoon()
    {
        Assert.Equal(new MaintenanceState(false, false), State(Job()));
    }

    private static Project ByMeter(
        decimal due = 1000,
        decimal? remind = 25,
        string? meter = "Port engine hours",
        DateTimeOffset? dueDate = null
    ) =>
        Job(due: dueDate, info: value =>
            value with
            {
                MeterId = meter,
                DueReading = due,
                RemindUsage = remind,
            }
        );

    [Fact]
    public void TheMeterAtTheDueReadingIsOverdueAndOneBelowIsNot()
    {
        Assert.True(State(ByMeter(), 1000m).Overdue);
        Assert.True(State(ByMeter(), 1000.01m).Overdue);
        Assert.False(State(ByMeter(), 999.99m).Overdue);
    }

    [Fact]
    public void DueSoonByMeterStartsExactlyRemindUsageBeforeTheDueReading()
    {
        Assert.True(State(ByMeter(), 975m).DueSoon);
        Assert.False(State(ByMeter(), 974.99m).DueSoon);
        Assert.False(State(ByMeter(remind: null), 999m).DueSoon);
    }

    [Fact]
    public void AMeterWithNoReadingYetIsNotOverdueOrDueSoonByIt()
    {
        Assert.Equal(
            new MaintenanceState(false, false),
            State(ByMeter(), null)
        );
    }

    [Fact]
    public void AReadingMeansNothingToAJobThatFollowsNoMeter()
    {
        Assert.False(State(ByMeter(meter: null), 5000m).Overdue);
    }

    [Fact]
    public void BothRulesMakeAJobOverdueWhicheverComesFirst()
    {
        Project dateFirst = ByMeter(dueDate: BoatNoon(2027, 3, 1));
        Project meterFirst = ByMeter(dueDate: BoatNoon(2027, 6, 1));

        Assert.True(State(dateFirst, 10m).Overdue);
        Assert.True(State(meterFirst, 1000m).Overdue);
        Assert.False(State(meterFirst, 10m).Overdue);
    }

    // ---- validation

    private static Result Check(Project project, DateTimeOffset? now = null) =>
        MaintenanceRules.Validate(project, CalendarAt(now ?? _now));

    private static void AssertRefuses(Result result, string field)
    {
        Assert.Equal(ErrorKind.Validation, result.Error?.Kind);
        Assert.Contains(field, result.Error!.FieldErrors!.Keys);
    }

    [Fact]
    public void AProjectHasNoMaintenanceFieldsAndAJobMustHaveThem()
    {
        Project plain = Job() with
        {
            Kind = ProjectKind.Project,
            Maintenance = null,
        };

        Assert.True(Check(plain).IsSuccess);
        AssertRefuses(
            Check(plain with { Maintenance = new MaintenanceInfo("s") }),
            "maintenance"
        );
        AssertRefuses(Check(Job() with { Maintenance = null }), "maintenance");
        AssertRefuses(Check(Job() with { Kind = (ProjectKind)7 }), "kind");
    }

    [Theory]
    [InlineData(0, false)]
    [InlineData(1, true)]
    [InlineData(3650, true)]
    [InlineData(3651, false)]
    public void RepeatDaysAreFromOneToThreeThousandSixHundredFifty(
        int days,
        bool allowed
    )
    {
        Result result = Check(Job(info: v => v with { RepeatDays = days }));

        Assert.Equal(allowed, result.IsSuccess);
        if (!allowed)
        {
            AssertRefuses(result, "maintenance.repeatDays");
        }
    }

    [Theory]
    [InlineData(0, false)]
    [InlineData(1, true)]
    [InlineData(365, true)]
    [InlineData(366, false)]
    public void RemindDaysAreFromOneToThreeHundredSixtyFive(
        int days,
        bool allowed
    )
    {
        Result result = Check(Job(info: v => v with { RemindDays = days }));

        Assert.Equal(allowed, result.IsSuccess);
        if (!allowed)
        {
            AssertRefuses(result, "maintenance.remindDays");
        }
    }

    [Theory]
    [InlineData("0", false)]
    [InlineData("0.5", false)]
    [InlineData("1", true)]
    [InlineData("1000000", true)]
    [InlineData("1000001", false)]
    public void RepeatAndRemindUsageAreWholeNumbersFromOneToAMillion(
        string text,
        bool allowed
    )
    {
        decimal usage = decimal.Parse(
            text,
            System.Globalization.CultureInfo.InvariantCulture
        );

        Result repeat = Check(
            Job(info: v =>
                v with
                {
                    MeterId = "Generator hours",
                    RepeatUsage = usage,
                }
            )
        );
        Result remind = Check(
            Job(info: v =>
                v with
                {
                    MeterId = "Generator hours",
                    RemindUsage = usage,
                }
            )
        );

        Assert.Equal(allowed, repeat.IsSuccess);
        Assert.Equal(allowed, remind.IsSuccess);
        if (!allowed)
        {
            AssertRefuses(repeat, "maintenance.repeatUsage");
            AssertRefuses(remind, "maintenance.remindUsage");
        }
    }

    [Theory]
    [InlineData("-0.01", false)]
    [InlineData("0", true)]
    [InlineData("4370.55", true)]
    [InlineData("4370.555", false)]
    [InlineData("10000000", true)]
    [InlineData("10000000.01", false)]
    public void ReadingsAreFromZeroToTenMillionWithTwoDecimals(
        string text,
        bool allowed
    )
    {
        decimal reading = decimal.Parse(
            text,
            System.Globalization.CultureInfo.InvariantCulture
        );

        Result due = Check(
            Job(info: v =>
                v with
                {
                    MeterId = "Generator hours",
                    DueReading = reading,
                }
            )
        );
        Result done = Check(
            Job(info: v =>
                v with
                {
                    MeterId = "Generator hours",
                    DoneReading = reading,
                }
            )
        );

        Assert.Equal(allowed, due.IsSuccess);
        Assert.Equal(allowed, done.IsSuccess);
    }

    [Fact]
    public void AMeterMustBeNamedForReadings()
    {
        AssertRefuses(
            Check(Job(info: v => v with { DueReading = 5 })),
            "maintenance.meterId"
        );
        Assert.True(
            Check(
                Job(info: v => v with { MeterId = "series-1", DueReading = 5 })
            ).IsSuccess
        );
    }

    [Fact]
    public void CompletingAJobThatRepeatsByUsageNeedsTheReadingDone()
    {
        Project job = Job(ProjectStatus.Complete, info: v =>
            v with
            {
                MeterId = "Generator hours",
                RepeatUsage = 250,
            }
        );

        AssertRefuses(Check(job), "maintenance.doneReading");
        Assert.True(
            Check(
                job with
                {
                    Maintenance = job.Maintenance! with { DoneReading = 10 },
                }
            ).IsSuccess
        );
        Assert.True(
            Check(job with { Status = ProjectStatus.Active }).IsSuccess
        );
        Assert.True(
            Check(job with { Status = ProjectStatus.Cancelled }).IsSuccess
        );
    }

    [Fact]
    public void TheDateDoneCanBeTodayOnTheBoatsCalendarButNotTomorrow()
    {
        DateTimeOffset lateAboard = new(2027, 3, 13, 2, 0, 0, TimeSpan.Zero);

        Assert.True(
            Check(
                Job(ProjectStatus.Complete, completed: BoatNoon(2027, 3, 12)),
                now: lateAboard
            ).IsSuccess
        );
        AssertRefuses(
            Check(
                Job(ProjectStatus.Complete, completed: BoatNoon(2027, 3, 13))
            ),
            "completedDate"
        );
    }

    // ---- renewals

    private static Project Renewal(
        ProjectStatus status = ProjectStatus.Planned,
        DateTimeOffset? due = null,
        DateTimeOffset? completed = null,
        int? days = 365
    ) =>
        Job(status, due, completed, value =>
            value with
            {
                RepeatDays = days,
                Renewal = true,
            }
        );

    private static NextJobPlan? Renewed(
        Project job,
        DateTimeOffset? renewedTo = null,
        bool notRenewing = false
    ) =>
        MaintenanceRules.NextJob(
            job,
            [],
            NewId,
            _now,
            _boat,
            new RenewalChoice(renewedTo, notRenewing)
        );

    [Fact]
    public void ARenewalDoneLateCountsFromItsDueDateNotTheDateDone()
    {
        Project job = Renewal(
            ProjectStatus.Complete,
            due: BoatNoon(2027, 1, 10),
            completed: BoatNoon(2027, 3, 1)
        );

        Assert.Equal(BoatNoon(2028, 1, 10), Next(job)!.Job.DueDate);
        Assert.True(Next(job)!.Job.Maintenance!.Renewal);
    }

    [Fact]
    public void ARenewalDoneEarlyCountsFromItsDueDateNotTheDateDone()
    {
        Project job = Renewal(
            ProjectStatus.Complete,
            due: BoatNoon(2027, 6, 1),
            completed: BoatNoon(2027, 3, 1),
            days: 30
        );

        Assert.Equal(BoatNoon(2027, 7, 1), Next(job)!.Job.DueDate);
    }

    [Fact]
    public void ANewDateSentIsTheNextDueDateAsSent()
    {
        Project job = Renewal(
            ProjectStatus.Complete,
            due: BoatNoon(2027, 1, 10),
            completed: BoatNoon(2027, 3, 1)
        );
        DateTimeOffset sent = BoatNoon(2028, 5, 20);

        Assert.Equal(sent, Renewed(job, renewedTo: sent)!.Job.DueDate);
    }

    [Fact]
    public void NotRenewingCreatesNoNextJob()
    {
        Project job = Renewal(
            ProjectStatus.Complete,
            due: BoatNoon(2027, 1, 1)
        );

        Assert.Null(Renewed(job, notRenewing: true));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void SkippingARenewalCreatesNoNextJob(bool withChoice)
    {
        Project job = Renewal(
            ProjectStatus.Cancelled,
            due: BoatNoon(2027, 1, 1)
        );

        Assert.Null(withChoice ? Renewed(job) : Next(job));
    }

    [Fact]
    public void ARenewalWithNoDueDateCountsFromTheDateDone()
    {
        Project job = Renewal(
            ProjectStatus.Complete,
            completed: BoatNoon(2027, 3, 1),
            days: 10
        );

        Assert.Equal(BoatNoon(2027, 3, 11), Next(job)!.Job.DueDate);
    }

    [Fact]
    public void ARenewalWithNoDueDateAndNoDateDoneCountsFromNow()
    {
        Project job = Renewal(ProjectStatus.Complete, days: 10);

        Assert.Equal(
            BoatNoon(2027, 3, 22) - TimeSpan.FromHours(2),
            Next(job)!.Job.DueDate
        );
    }

    [Fact]
    public void AServiceCountsFromTheDateDoneWhateverARenewalChoiceSays()
    {
        Project job = Job(
            ProjectStatus.Complete,
            due: BoatNoon(2027, 1, 10),
            completed: BoatNoon(2027, 3, 1),
            info: value => value with { RepeatDays = 14 }
        );

        Assert.Equal(BoatNoon(2027, 3, 15), Renewed(job)!.Job.DueDate);
        Assert.Equal(BoatNoon(2027, 3, 15), Next(job)!.Job.DueDate);
    }

    [Fact]
    public void ASkippedServiceStillCreatesItsNextJob()
    {
        Project job = Job(
            ProjectStatus.Cancelled,
            due: BoatNoon(2027, 3, 1),
            info: value => value with { RepeatDays = 30 }
        );

        Assert.Equal(BoatNoon(2027, 3, 31), Next(job)!.Job.DueDate);
    }

    [Fact]
    public void ARenewalWithNoMeterCreatesNoReading()
    {
        Project job = Renewal(
            ProjectStatus.Complete,
            due: BoatNoon(2027, 1, 1)
        );

        MaintenanceInfo info = Next(job)!.Job.Maintenance!;

        Assert.Null(info.MeterId);
        Assert.Null(info.DueReading);
    }

    [Fact]
    public void ANewDateOrNotRenewingBelongsToACompletedRenewalOnly()
    {
        Project open = Renewal();
        Project done = open with { Status = ProjectStatus.Complete };
        Project service = Job(ProjectStatus.Complete);
        RenewalChoice newDate = new(BoatNoon(2028, 1, 1), false);
        RenewalChoice notRenewing = new(null, true);

        Assert.True(
            MaintenanceRules.ValidateRenewal(open, done, newDate).IsSuccess
        );
        Assert.True(
            MaintenanceRules.ValidateRenewal(open, done, notRenewing).IsSuccess
        );
        Assert.True(
            MaintenanceRules.ValidateRenewal(open, done, null).IsSuccess
        );
        AssertRefuses(
            MaintenanceRules.ValidateRenewal(open, open, newDate),
            "maintenance.renewedTo"
        );
        AssertRefuses(
            MaintenanceRules.ValidateRenewal(
                open,
                open with
                {
                    Status = ProjectStatus.Cancelled,
                },
                notRenewing
            ),
            "maintenance.notRenewing"
        );
        AssertRefuses(
            MaintenanceRules.ValidateRenewal(null, done, newDate),
            "maintenance.renewedTo"
        );
        AssertRefuses(
            MaintenanceRules.ValidateRenewal(done, done, newDate),
            "maintenance.renewedTo"
        );
        AssertRefuses(
            MaintenanceRules.ValidateRenewal(
                service with
                {
                    Status = ProjectStatus.Planned,
                },
                service,
                newDate
            ),
            "maintenance.renewedTo"
        );
    }

    // The boat's 10:00, which is _now's time of day on the boat.
    private static DateTimeOffset BoatTen(int year, int month, int day) =>
        new DateTimeOffset(
            new DateTime(year, month, day, 10, 0, 0),
            _boat.GetUtcOffset(new DateTime(year, month, day, 10, 0, 0))
        ).ToUniversalTime();

    private static Project Bare(MaintenanceInfo info) =>
        Job() with
        {
            DueDate = null,
            Maintenance = info,
        };

    [Fact]
    public void AnEmptyDueDateWithRepeatDaysIsFilledFromNow()
    {
        Project filled = MaintenanceRules.WithDefaultDueDate(
            Bare(new MaintenanceInfo("series-1") { RepeatDays = 30 }),
            _now,
            _boat
        );

        Assert.Equal(BoatTen(2027, 4, 11), filled.DueDate);
    }

    [Fact]
    public void TheStartDateIsTheBaseWhenThereIsOne()
    {
        Project job = Bare(
            new MaintenanceInfo("series-1") { RepeatDays = 10 }
        ) with
        {
            StartDate = BoatNoon(2027, 4, 1),
        };

        Project filled = MaintenanceRules.WithDefaultDueDate(job, _now, _boat);

        Assert.Equal(BoatNoon(2027, 4, 11), filled.DueDate);
    }

    [Fact]
    public void ADueDateTheCallerSentIsNeverOverwritten()
    {
        Project job = Job(due: BoatNoon(2027, 3, 22), info: info =>
            info with
            {
                RepeatDays = 30,
            }
        );

        Project kept = MaintenanceRules.WithDefaultDueDate(job, _now, _boat);

        Assert.Equal(BoatNoon(2027, 3, 22), kept.DueDate);
    }

    [Fact]
    public void ARuleByMeterOnlyInventsNoDate()
    {
        Project job = Bare(
            new MaintenanceInfo("series-1")
            {
                MeterId = "m-1",
                RepeatUsage = 250,
            }
        );

        Assert.Null(
            MaintenanceRules.WithDefaultDueDate(job, _now, _boat).DueDate
        );
    }

    [Fact]
    public void AJobWithNoMeterAtAllWorksFromCreateToSkipAndComplete()
    {
        Project job = MaintenanceRules.WithDefaultDueDate(
            Bare(new MaintenanceInfo("series-1") { RepeatDays = 365 }),
            _now,
            _boat
        );
        Assert.True(MaintenanceRules.Validate(job, CalendarAt(_now)).IsSuccess);

        MaintenanceState early = MaintenanceRules.StateOf(
            job,
            null,
            CalendarAt(_now),
            14
        );
        MaintenanceState late = MaintenanceRules.StateOf(
            job,
            null,
            CalendarAt(_now.AddDays(366)),
            14
        );
        Assert.Equal(new MaintenanceState(false, false), early);
        Assert.True(late.Overdue);

        Project done = job with
        {
            Status = ProjectStatus.Complete,
            CompletedDate = _now,
        };
        Assert.True(
            MaintenanceRules.Validate(done, CalendarAt(_now)).IsSuccess
        );
        Assert.Equal(BoatTen(2028, 3, 11), Next(done)!.Job.DueDate);
        Project skipped = job with { Status = ProjectStatus.Cancelled };
        Assert.Equal(BoatTen(2029, 3, 11), Next(skipped)!.Job.DueDate);
    }

    [Fact]
    public void AJobDueSoonOnItsFilledDateShowsDueSoon()
    {
        Project job = MaintenanceRules.WithDefaultDueDate(
            Bare(new MaintenanceInfo("series-1") { RepeatDays = 10 }),
            _now,
            _boat
        );

        MaintenanceState state = MaintenanceRules.StateOf(
            job,
            null,
            CalendarAt(_now),
            14
        );

        Assert.True(state.DueSoon);
    }

    [Fact]
    public void TheDateIsCountedOnTheBoatsCalendarNearMidnight()
    {
        // 23:30 on 12 March in New York is 04:30 UTC on the 13th; the day
        // is still the 12th on the boat, and so is the time of day kept.
        DateTimeOffset lateEvening = new(2027, 3, 13, 4, 30, 0, TimeSpan.Zero);
        Project job = Bare(
            new MaintenanceInfo("series-1") { RepeatDays = 2 }
        ) with
        {
            StartDate = lateEvening,
        };

        Project filled = MaintenanceRules.WithDefaultDueDate(job, _now, _boat);

        // 14 March 23:30 is after the clocks went forward: EDT, UTC-4.
        Assert.Equal(
            new DateTimeOffset(2027, 3, 15, 3, 30, 0, TimeSpan.Zero),
            filled.DueDate
        );
    }

    [Fact]
    public void ARuleAddedLaterFillsTheDateAndRemovingItKeepsTheDate()
    {
        Project before = Bare(new MaintenanceInfo("series-1"));
        Assert.Null(
            MaintenanceRules.WithDefaultDueDate(before, _now, _boat).DueDate
        );

        Project withRule = MaintenanceRules.WithDefaultDueDate(
            before with
            {
                Maintenance = new MaintenanceInfo("series-1")
                {
                    RepeatDays = 7,
                },
            },
            _now,
            _boat
        );
        Assert.Equal(BoatTen(2027, 3, 19), withRule.DueDate);

        Project removed = MaintenanceRules.WithDefaultDueDate(
            withRule with
            {
                Maintenance = new MaintenanceInfo("series-1"),
            },
            _now.AddDays(1),
            _boat
        );
        Assert.Equal(withRule.DueDate, removed.DueDate);
    }

    [Fact]
    public void AClosedJobAndAProjectAreLeftAlone()
    {
        Project closed = Bare(
            new MaintenanceInfo("series-1") { RepeatDays = 5 }
        ) with
        {
            Status = ProjectStatus.Complete,
        };
        Project project = Bare(
            new MaintenanceInfo("series-1") { RepeatDays = 5 }
        ) with
        {
            Kind = ProjectKind.Project,
        };

        Assert.Null(
            MaintenanceRules.WithDefaultDueDate(closed, _now, _boat).DueDate
        );
        Assert.Null(
            MaintenanceRules.WithDefaultDueDate(project, _now, _boat).DueDate
        );
    }
}
