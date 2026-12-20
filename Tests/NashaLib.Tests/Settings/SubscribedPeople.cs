/*
 * Module Name
 *
 *      SubscribedPeople.cs
 *
 * Reference
 *
 *      docs/architecture/notify/alarm-delivery.md section 6
 *
 * Abstract
 *
 *      Test helper: a people store holding people who have subscribed to
 *      Pushover alarms, and the alert-list check built over it.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using Microsoft.Extensions.Time.Testing;
using NashaLib.Notify;
using NashaLib.People;
using NashaLib.Settings;

namespace NashaLib.Tests;

internal static class SubscribedPeople
{
    public const string First = "00000000-0000-4000-8000-000000000001";

    public const string Second = "00000000-0000-4000-8000-000000000002";

    public const string Third = "00000000-0000-4000-8000-000000000003";

    // Ids ...01 to ...03 have subscribed; ...04 is a person who has not.
    public const string NotSubscribed = "00000000-0000-4000-8000-000000000004";

    public static AlertRecipientsCheck CheckOver(
        ISettingsReader reader,
        FakeTimeProvider time
    )
    {
        InMemoryPeopleStore people = new(time);
        DateTimeOffset seen = time.GetUtcNow();
        foreach (string id in new[] { First, Second, Third })
        {
            people.Put(
                new PersonRecord(
                    id,
                    "Person " + id[^1],
                    id + "@x",
                    ["owner"],
                    seen
                )
                {
                    PushoverKey = "uAAAAAAAAAAAAAAAAAAAAAAAAAAAAA",
                }
            );
        }

        people.Put(
            new PersonRecord(
                NotSubscribed,
                "Not subscribed",
                "ns@x",
                ["owner"],
                seen
            )
        );
        return new AlertRecipientsCheck(people, reader);
    }
}
