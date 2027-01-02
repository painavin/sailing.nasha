/*
 * Module Name
 *
 *      ImportClassifierFacts.cs
 *
 * Reference
 *
 *      docs/architecture/export/sqlite-archive.md section 7.2
 *
 * Abstract
 *
 *      The classifier: new, same and different; the person fields belong to
 *      the target once a document exists there.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System.Collections.Generic;
using NashaLib.Export;
using Xunit;

namespace NashaLib.Tests;

public sealed class ImportClassifierFacts
{
    private const string Project =
        """{"id":"project:p1","type":"project","vesselId":"nasha","title":"Winch"}""";

    [Fact]
    public void A_document_not_in_the_target_is_new()
    {
        Assert.Equal(ImportClass.New, ImportClassifier.Classify(Project, null));
    }

    [Fact]
    public void Key_order_and_system_properties_do_not_make_a_document_different()
    {
        string stored =
            """{"title":"Winch","_etag":"\"x\"","_ts":5,"vesselId":"nasha","type":"project","id":"project:p1"}""";

        Assert.Equal(
            ImportClass.Same,
            ImportClassifier.Classify(Project, stored)
        );
    }

    [Fact]
    public void One_changed_value_makes_a_document_different()
    {
        string stored =
            """{"id":"project:p1","type":"project","vesselId":"nasha","title":"Winches"}""";

        Assert.Equal(
            ImportClass.Different,
            ImportClassifier.Classify(Project, stored)
        );
    }

    [Fact]
    public void A_document_that_differs_only_in_person_fields_is_the_same()
    {
        string archived =
            """{"id":"project:p1","type":"project","title":"Winch","assignedTo":"old","createdBy":"old","updatedBy":"old","stamp":{"createdBy":"old","updatedBy":"old"}}""";
        string stored =
            """{"id":"project:p1","type":"project","title":"Winch","assignedTo":"new","createdBy":"new","updatedBy":"new","stamp":{"createdBy":"new","updatedBy":"new"}}""";

        Assert.Equal(
            ImportClass.Same,
            ImportClassifier.Classify(archived, stored)
        );
    }

    [Fact]
    public void A_person_field_on_one_side_only_is_still_the_same()
    {
        string archived =
            """{"id":"task:t1","type":"task","title":"Mend","assignedTo":"old"}""";
        string stored = """{"id":"task:t1","type":"task","title":"Mend"}""";

        Assert.Equal(
            ImportClass.Same,
            ImportClassifier.Classify(archived, stored)
        );
    }

    [Fact]
    public void A_change_in_another_field_is_different_whatever_the_people()
    {
        string archived =
            """{"id":"task:t1","type":"task","title":"Mend","assignedTo":"old"}""";
        string stored =
            """{"id":"task:t1","type":"task","title":"Mended","assignedTo":"new"}""";

        Assert.Equal(
            ImportClass.Different,
            ImportClassifier.Classify(archived, stored)
        );
    }

    [Fact]
    public void Overwrite_keeps_the_targets_person_fields_and_replaces_the_rest()
    {
        string archived =
            """{"id":"task:t1","type":"task","title":"Mend","assignedTo":"old","stamp":{"createdBy":"old","at":1}}""";
        string stored =
            """{"id":"task:t1","type":"task","title":"Old title","assignedTo":"new","stamp":{"createdBy":"new","at":2}}""";

        string kept = ImportClassifier.KeepTargetPersonFields(archived, stored);

        Assert.Equal(
            ArchiveJson.ForExport(
                """{"id":"task:t1","type":"task","title":"Mend","assignedTo":"new","stamp":{"createdBy":"new","at":1}}"""
            ),
            kept
        );
    }

    [Fact]
    public void Overwrite_drops_a_person_field_the_target_does_not_have()
    {
        string kept = ImportClassifier.KeepTargetPersonFields(
            """{"id":"task:t1","type":"task","assignedTo":"old"}""",
            """{"id":"task:t1","type":"task"}"""
        );

        Assert.DoesNotContain("assignedTo", kept);
    }

    [Fact]
    public void A_file_is_the_same_only_with_equal_size_and_hash()
    {
        ArchiveFileInfo entry = new(
            "media",
            "nasha/a",
            null,
            new Dictionary<string, string>(),
            3,
            "abc"
        );

        Assert.Equal(
            ImportClass.New,
            ImportClassifier.Classify(entry, null, null)
        );
        Assert.Equal(
            ImportClass.Same,
            ImportClassifier.Classify(entry, 3, "ABC")
        );
        Assert.Equal(
            ImportClass.Different,
            ImportClassifier.Classify(entry, 4, "abc")
        );
        Assert.Equal(
            ImportClass.Different,
            ImportClassifier.Classify(entry, 3, "abd")
        );
    }
}
