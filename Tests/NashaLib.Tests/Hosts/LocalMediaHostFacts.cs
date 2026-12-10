/*
 * Module Name
 *
 *      LocalMediaHostFacts.cs
 *
 * Abstract
 *
 *      Photos and PDFs through NashaWeb in Local (decision #58): the whole flow over HTTP with the signed local-media links,
 *      the HTTP answers (Cache-Control, status codes, the Location-free JSON), Capture left out of Crew's responses, and the
 *      local-media route refusing an unsigned, wrong-verb or expired link.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text.Json;
using System.Threading.Tasks;

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;

using NashaApi.Apis;

using NashaLib.Directory;
using NashaLib.Domain.Logbook;
using NashaLib.Storage;

using Xunit;

namespace NashaLib.Tests;

public class LocalMediaHostFacts
{
    private static readonly JsonSerializerOptions _web = new(JsonSerializerDefaults.Web);

    private static readonly PortalPerson[] _people =
    [
        new("00000000-0000-4000-8000-00000000d001", "Dev Owner", ["owner"]),
        new("00000000-0000-4000-8000-00000000d002", "Dev Editor", ["editor"]),
        new("00000000-0000-4000-8000-00000000d003", "Dev Crew", ["crew"]),
    ];

    private static async Task<WebApplication> StartAsync()
    {
        var built = NashaWeb.Program.TryBuild(
            ["--Nasha:Environment=Local", "--Nasha:SiteRoot=/nonexistent-nasha-site"],
            builder =>
            {
                builder.WebHost.UseTestServer();
                builder.Services.AddSingleton<IPeopleDirectory>(new FakePeopleDirectory(_people));
            });
        Assert.True(built.IsSuccess, built.Error?.Message);
        await built.Value.StartAsync();
        return built.Value;
    }

    private static HttpClient ClientFor(WebApplication app, string? devUser)
    {
        var client = new HttpClient(app.GetTestServer().CreateHandler()) { BaseAddress = new Uri("http://localhost") };
        if (devUser is not null)
        {
            client.DefaultRequestHeaders.Add("Cookie", $"nasha_dev_user={devUser}");
        }

        return client;
    }

    private static async Task<T> ReadAsync<T>(HttpResponseMessage response)
    {
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<T>(_web))!;
    }

    private static byte[] Jpeg(int size) => LogbookApiFixture.FileBytes(NoteMedia.JpegType, size);

    [Fact]
    public async Task APhotoGoesUpThroughTheSignedLinkIsCompletedAndIsReadBack()
    {
        await using var app = await StartAsync();
        using var editor = ClientFor(app, "editor");
        using var crew = ClientFor(app, "crew");
        using var anonymous = ClientFor(app, null);
        var project = await ReadAsync<ProjectResponse>(await editor.PostAsJsonAsync(
            "/api/vessels/nasha/projects",
            new ProjectRequest("Winch", null, "Rigging", ProjectPriority.Normal, ProjectStatus.Planned, null, null, null, null, null), _web));
        var note = await ReadAsync<ProjectNoteResponse>(await editor.PostAsJsonAsync($"/api/vessels/nasha/projects/{project.Id}/notes", LogbookApiFixture.NoteRequest(), _web));
        var attachments = $"/api/vessels/nasha/projects/{project.Id}/notes/{note.Id}/attachments";

        using var requestedResponse = await editor.PostAsJsonAsync(
            attachments, LogbookApiFixture.UploadRequest(800) with { Caption = "Winch", Capture = new AttachmentCapture(DateTimeOffset.UtcNow, 26.1, -80.1) }, _web);
        var requested = await ReadAsync<UploadAttachmentResponse>(requestedResponse);
        Assert.True(requestedResponse.Headers.CacheControl?.NoStore);

        // The browser's PUT carries no sign-in: the signature in the link is the credential.
        using var put = await anonymous.PutAsync(requested.Upload.Url, new ByteArrayContent(Jpeg(800)));
        Assert.Equal(HttpStatusCode.Created, put.StatusCode);
        var completed = await ReadAsync<ProjectNoteResponse>(await editor.PostAsync($"{attachments}/{requested.Attachment.Id}/complete", null));
        Assert.Equal(NoteAttachmentStatus.Ready, completed.Attachments.Single().Status);
        Assert.NotNull(completed.Attachments.Single().Capture);

        var asCrew = await ReadAsync<ProjectNoteListResponse>(await crew.GetAsync($"/api/vessels/nasha/projects/{project.Id}/notes"));
        Assert.Null(asCrew.Notes.Single().Attachments.Single().Capture);
        Assert.Equal("Winch", asCrew.Notes.Single().Attachments.Single().Caption);

        var read = await ReadAsync<AttachmentReadResponse>(await crew.GetAsync($"{attachments}/{requested.Attachment.Id}"));
        using var file = await anonymous.GetAsync(read.Url);
        Assert.Equal(HttpStatusCode.OK, file.StatusCode);
        Assert.Equal("image/jpeg", file.Content.Headers.ContentType?.MediaType);
        Assert.True(file.Headers.CacheControl?.NoStore, "private, no-store");
        Assert.Equal(800, (await file.Content.ReadAsByteArrayAsync()).Length);

        using var deleted = await editor.DeleteAsync($"{attachments}/{requested.Attachment.Id}");
        Assert.Equal(HttpStatusCode.OK, deleted.StatusCode);
        using var gone = await anonymous.GetAsync(read.Url);
        Assert.Equal(HttpStatusCode.NotFound, gone.StatusCode);
    }

    [Fact]
    public async Task CrewCannotAskForAnUploadAndAnonymousIsNotSignedIn()
    {
        await using var app = await StartAsync();
        using var editor = ClientFor(app, "editor");
        var project = await ReadAsync<ProjectResponse>(await editor.PostAsJsonAsync(
            "/api/vessels/nasha/projects",
            new ProjectRequest("Winch", null, "Rigging", ProjectPriority.Normal, ProjectStatus.Planned, null, null, null, null, null), _web));
        var note = await ReadAsync<ProjectNoteResponse>(await editor.PostAsJsonAsync($"/api/vessels/nasha/projects/{project.Id}/notes", LogbookApiFixture.NoteRequest(), _web));
        var attachments = $"/api/vessels/nasha/projects/{project.Id}/notes/{note.Id}/attachments";
        using var crew = ClientFor(app, "crew");
        using var anonymous = ClientFor(app, null);

        using var asCrew = await crew.PostAsJsonAsync(attachments, LogbookApiFixture.UploadRequest(), _web);
        using var asAnonymous = await anonymous.PostAsJsonAsync(attachments, LogbookApiFixture.UploadRequest(), _web);
        using var readAnonymous = await anonymous.GetAsync($"{attachments}/{LogbookApiFixture.PhotoId}");

        Assert.Equal(HttpStatusCode.Forbidden, asCrew.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, asAnonymous.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, readAnonymous.StatusCode);
    }

    [Fact]
    public async Task TheLocalMediaRouteRefusesAnythingWithoutAValidSignature()
    {
        await using var app = await StartAsync();
        using var client = ClientFor(app, null);
        var blob = NoteMedia.BlobName("nasha", LogbookIds.NewId(), LogbookIds.NewId());

        using var unsigned = await client.PutAsync($"/api/local-media/{blob}", new ByteArrayContent([1]));
        using var forged = await client.PutAsync($"/api/local-media/{blob}?sp=w&se=99999999999&sig=AAAA", new ByteArrayContent([1]));
        using var read = await client.GetAsync($"/api/local-media/{blob}?sp=r&se=99999999999&sig=AAAA");

        Assert.All(new[] { unsigned, forged, read }, response => Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode));
        Assert.Equal("application/problem+json", unsigned.Content.Headers.ContentType?.MediaType);
    }

    [Fact]
    public async Task TheLocalMediaRouteIsNotInTheOpenApiDocument()
    {
        await using var app = await StartAsync();
        using var client = ClientFor(app, null);

        var document = await client.GetStringAsync("/openapi/v1.json");

        Assert.DoesNotContain("local-media", document, StringComparison.Ordinal);
        Assert.Contains("RequestAttachmentUpload", document, StringComparison.Ordinal);
    }
}
