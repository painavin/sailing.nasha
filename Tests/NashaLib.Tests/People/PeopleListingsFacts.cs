/*
 * Module Name
 *
 *      PeopleListingsFacts.cs
 *
 * Abstract
 *
 *      Tests: people listings.
 *
 * Author
 *
 *      Navin Pai
 *
 */
// Facts about the people list query (PeopleListings): groups and counts, the
// search, paging on a cursor, the limits and names only.
using System;
using System.Collections.Generic;
using System.Linq;
using NashaLib.Common;
using NashaLib.People;
using Xunit;

namespace NashaLib.Tests;

public sealed class PeopleListingsFacts
{
    private static PortalPerson Person(
        int number,
        string name,
        params string[] roles
    ) =>
        new(
            $"00000000-0000-4000-8000-{number:D12}",
            name,
            roles,
            $"person{number}@example.com"
        );

    private static PeopleList Build(
        IEnumerable<PortalPerson> people,
        PeopleQuery? query = null
    ) => PeopleListings.Build(people, query ?? new PeopleQuery()).Value;

    // 150 made-up people: 1 owner, 2 editors, 12 crew, 5 lookouts and the rest
    // guests.
    private static List<PortalPerson> Crowd()
    {
        List<PortalPerson> people = new() { Person(0, "Owen Owner", "owner") };
        for (int editorIdx = 1; editorIdx <= 2; editorIdx++)
        {
            people.Add(
                Person(editorIdx, $"Edie Editor {editorIdx:D2}", "editor")
            );
        }

        for (int crewIdx = 10; crewIdx < 22; crewIdx++)
        {
            people.Add(Person(crewIdx, $"Cass Crew {crewIdx:D3}", "crew"));
        }

        for (int lookoutIdx = 30; lookoutIdx < 35; lookoutIdx++)
        {
            people.Add(
                Person(lookoutIdx, $"Lou Lookout {lookoutIdx:D3}", "lookout")
            );
        }

        for (int guestIdx = 100; people.Count < 150; guestIdx++)
        {
            people.Add(Person(guestIdx, $"Guest Visitor {guestIdx:D3}"));
        }

        return people;
    }

    [Fact]
    public void ThePeopleSitInTheirHighestRoleAndAnUnknownOrMissingRoleIsAGuest()
    {
        PeopleList list = Build([
            Person(1, "Both Roles", "lookout", "crew"),
            Person(2, "Boss", "owner", "crew"),
            Person(3, "Nobody Special"),
            Person(4, "Old Name", "shorecontact"),
        ]);

        Assert.Equal(
            ["owner", "editor", "lookout", "crew", "guest"],
            list.Groups.Select(group => group.Role)
        );
        Assert.Equal([1, 0, 1, 0, 2], list.Groups.Select(group => group.Total));
        PersonRow lookout = list
            .Groups.Single(group => group.Role == "lookout")
            .People.Single();
        Assert.Equal("Both Roles", lookout.Name);
        Assert.Equal(["lookout", "crew"], lookout.Roles);
        Assert.Equal(4, list.Total);
    }

    [Fact]
    public void DisabledPeopleAreLeftOutOfEveryCount()
    {
        PortalPerson disabled = Person(9, "Gone Person", "crew") with
        {
            DisabledAt = DateTimeOffset.UnixEpoch,
        };

        PeopleList list = Build([Person(1, "Here Person", "crew"), disabled]);

        Assert.Equal(1, list.Total);
        Assert.Equal(
            1,
            list.Groups.Single(group => group.Role == "crew").Total
        );
    }

    [Fact]
    public void TheFirstLoadHasEveryWorkingGroupsFirstTenAndTheGuestCountButNoGuestRows()
    {
        PeopleList list = Build(Crowd());

        Assert.Equal(150, list.Total);
        Assert.Equal(150, list.Matching);
        Assert.Equal(
            [1, 2, 5, 10],
            list.Groups.Take(4).Select(group => group.People.Count)
        );
        PeopleGroupPage crew = list.Groups.Single(group =>
            group.Role == "crew"
        );
        Assert.Equal(12, crew.Total);
        Assert.Equal(10, crew.People.Count);
        Assert.NotNull(crew.Next);
        PeopleGroupPage guests = list.Groups.Single(group =>
            group.Role == "guest"
        );
        Assert.Equal(130, guests.Total);
        Assert.False(guests.Included);
        Assert.Empty(guests.People);
        Assert.Null(guests.Next);
        // 1 + 2 + 10 + 5 working rows: a first load is a few dozen rows, never
        // the 150 people.
        Assert.Equal(18, list.Groups.Sum(group => group.People.Count));
    }

    [Fact]
    public void AskingForGuestsReturnsOnlyThatGroupInPagesOfTheRequestedSize()
    {
        PeopleList list = Build(
            Crowd(),
            new PeopleQuery { Role = Role.Guest, Take = 50 }
        );

        PeopleGroupPage guests = Assert.Single(list.Groups);
        Assert.True(guests.Included);
        Assert.Equal(50, guests.People.Count);
        Assert.NotNull(guests.Next);
    }

    [Fact]
    public void PagingWalksEveryRowOnceInNameOrderAndTheLastPageHasNoCursor()
    {
        List<PortalPerson> everyone = Crowd();
        string? after = null;
        List<string> seen = new();
        int pages = 0;
        do
        {
            PeopleGroupPage group = Assert.Single(
                Build(
                    everyone,
                    new PeopleQuery
                    {
                        Role = Role.Guest,
                        Take = 7,
                        After = after,
                    }
                ).Groups
            );
            seen.AddRange(group.People.Select(row => row.Name));
            after = group.Next;
            pages++;
        } while (after is not null);

        Assert.Equal(19, pages);
        Assert.Equal(130, seen.Count);
        Assert.Equal(130, seen.Distinct().Count());
        Assert.Equal(seen.OrderBy(name => name, StringComparer.Ordinal), seen);
    }

    [Fact]
    public void APersonWhoSignsInWhileYouPageNeitherRepeatsNorHidesARow()
    {
        List<PortalPerson> everyone = Crowd();
        PeopleGroupPage first = Assert.Single(
            Build(
                everyone,
                new PeopleQuery { Role = Role.Guest, Take = 10 }
            ).Groups
        );

        // One person sorts before the cursor and one after it: the next page
        // starts right after the last row seen.
        everyone.Add(Person(500, "Aaron Early"));
        everyone.Add(Person(501, "Guest Visitor 1100"));
        PeopleGroupPage second = Assert.Single(
            Build(
                everyone,
                new PeopleQuery
                {
                    Role = Role.Guest,
                    Take = 10,
                    After = first.Next,
                }
            ).Groups
        );

        Assert.Empty(
            second
                .People.Select(row => row.Name)
                .Intersect(first.People.Select(row => row.Name))
        );
        Assert.Equal("Guest Visitor 110", second.People[0].Name);
        Assert.DoesNotContain(second.People, row => row.Name == "Aaron Early");
        Assert.Contains(second.People, row => row.Name == "Guest Visitor 1100");
    }

    [Fact]
    public void PeopleWithTheSameNameAreOrderedAndPagedByAStableTieBreak()
    {
        List<PortalPerson> twins = Enumerable
            .Range(1, 5)
            .Select(number => Person(number, "Pat Twin", "crew"))
            .ToList();

        PeopleGroupPage first = Assert.Single(
            Build(twins, new PeopleQuery { Role = Role.Crew, Take = 2 }).Groups
        );
        PeopleGroupPage second = Assert.Single(
            Build(
                twins,
                new PeopleQuery
                {
                    Role = Role.Crew,
                    Take = 2,
                    After = first.Next,
                }
            ).Groups
        );
        PeopleGroupPage third = Assert.Single(
            Build(
                twins,
                new PeopleQuery
                {
                    Role = Role.Crew,
                    Take = 2,
                    After = second.Next,
                }
            ).Groups
        );

        Assert.Equal(
            [2, 2, 1],
            [first.People.Count, second.People.Count, third.People.Count]
        );
        Assert.Null(third.Next);
    }

    [Theory]
    [InlineData("jose", 1)]
    [InlineData("JOSÉ", 1)]
    [InlineData("  josé  ", 1)]
    [InlineData("garcia", 1)]
    [InlineData("josegarcia", 0)]
    [InlineData("é g", 1)]
    [InlineData("", 3)]
    [InlineData("   ", 3)]
    [InlineData("zzz", 0)]
    public void TheSearchIgnoresCaseAccentsAndSurroundingSpaces(
        string search,
        int expected
    )
    {
        PortalPerson[] people = new[]
        {
            Person(1, "José García", "crew"),
            Person(2, "Ann Lee", "owner"),
            Person(3, "Bob Ray"),
        };

        PeopleList list = Build(people, new PeopleQuery { Search = search });

        Assert.Equal(expected, list.Matching);
        Assert.Equal(3, list.Total);
    }

    [Fact]
    public void ASearchOpensTheGuestGroupAndCountsMatchesPerGroup()
    {
        PeopleList list = Build(
            Crowd(),
            new PeopleQuery { Search = "visitor 10" }
        );

        PeopleGroupPage guests = list.Groups.Single(group =>
            group.Role == "guest"
        );
        Assert.True(guests.Included);
        Assert.Equal(10, guests.Matching);
        Assert.Equal(130, guests.Total);
        Assert.Equal(10, list.Matching);
        Assert.Equal(
            0,
            list.Groups.Single(group => group.Role == "crew").Matching
        );
        Assert.Equal(10, guests.People.Count);
    }

    [Fact]
    public void TheLimitsAreBoundedAndReportedAsValidationErrors()
    {
        List<PortalPerson> people = Crowd();

        foreach (int take in new[] { 0, -1, PeopleListings.MaxTake + 1 })
        {
            Assert.Equal(
                ErrorKind.Validation,
                PeopleListings
                    .Build(people, new PeopleQuery { Take = take })
                    .Error!.Kind
            );
        }

        Assert.True(
            PeopleListings.Build(people, new PeopleQuery { Take = 1 }).IsSuccess
        );
        Assert.True(
            PeopleListings
                .Build(
                    people,
                    new PeopleQuery { Take = PeopleListings.MaxTake }
                )
                .IsSuccess
        );
        Assert.True(
            PeopleListings
                .Build(
                    people,
                    new PeopleQuery
                    {
                        Search = new string(
                            'a',
                            PeopleListings.MaxSearchLength
                        ),
                    }
                )
                .IsSuccess
        );
        Assert.Equal(
            ErrorKind.Validation,
            PeopleListings
                .Build(
                    people,
                    new PeopleQuery
                    {
                        Search = new string(
                            'a',
                            PeopleListings.MaxSearchLength + 1
                        ),
                    }
                )
                .Error!.Kind
        );
        Assert.Equal(
            ErrorKind.Validation,
            PeopleListings
                .Build(people, new PeopleQuery { Role = Role.Public })
                .Error!.Kind
        );
    }

    [Theory]
    [InlineData("not a cursor!")]
    [InlineData("AAAA")]
    [InlineData("")]
    public void AMadeUpPageMarkerIsRefused(string after)
    {
        Result<PeopleList> result = PeopleListings.Build(
            Crowd(),
            new PeopleQuery { Role = Role.Guest, After = after }
        );

        Assert.Equal(ErrorKind.Validation, result.Error!.Kind);
    }

    [Fact]
    public void APageMarkerNeedsARoleAndIsNotAnOversizedString()
    {
        PeopleGroupPage first = Assert.Single(
            Build(
                Crowd(),
                new PeopleQuery { Role = Role.Guest, Take = 5 }
            ).Groups
        );

        Assert.Equal(
            ErrorKind.Validation,
            PeopleListings
                .Build(Crowd(), new PeopleQuery { After = first.Next })
                .Error!.Kind
        );
        Assert.Equal(
            ErrorKind.Validation,
            PeopleListings
                .Build(
                    Crowd(),
                    new PeopleQuery
                    {
                        Role = Role.Guest,
                        After = new string('A', 5000),
                    }
                )
                .Error!.Kind
        );
    }

    [Fact]
    public void TheAnswerHoldsNamesAndRoleNamesOnlyNeverAnEmailAnIdOrATime()
    {
        string json = System.Text.Json.JsonSerializer.Serialize(
            Build(Crowd(), new PeopleQuery { Role = Role.Guest, Take = 50 }),
            System.Text.Json.JsonSerializerOptions.Web
        );

        Assert.DoesNotContain("example.com", json, StringComparison.Ordinal);
        Assert.DoesNotContain("00000000-0000", json, StringComparison.Ordinal);
        Assert.DoesNotContain(
            "email",
            json,
            StringComparison.OrdinalIgnoreCase
        );
        Assert.DoesNotContain(
            "disabledAt",
            json,
            StringComparison.OrdinalIgnoreCase
        );
        Assert.DoesNotContain(
            "objectId",
            json,
            StringComparison.OrdinalIgnoreCase
        );
    }

    [Theory]
    [InlineData("owner", true, Role.Owner)]
    [InlineData("guest", true, Role.Guest)]
    [InlineData("lookout", true, Role.Lookout)]
    [InlineData("Owner", false, Role.Public)]
    [InlineData("public", false, Role.Public)]
    [InlineData("", false, Role.Public)]
    [InlineData(null, false, Role.Public)]
    public void OnlyTheFiveGroupNamesParse(
        string? text,
        bool expected,
        Role role
    )
    {
        Assert.Equal(
            expected,
            PeopleListings.TryParseGroup(text, out Role parsed)
        );
        Assert.Equal(role, parsed);
    }
}
