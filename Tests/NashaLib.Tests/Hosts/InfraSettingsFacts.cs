/*
 * Module Name
 *
 *      InfraSettingsFacts.cs
 *
 * Reference
 *
 *      docs/architecture/logbook/photos-and-attachments.md section 1
 *      docs/architecture/site/domain-and-email.md section 1
 *      docs/architecture/notify/alarm-delivery.md
 *      docs/guides/deploy.md section 5.3a
 *
 * Abstract
 *
 *      Pins the Owner's data roles in Infra/ (deploy runbook §3): optional,
 *      least-privilege, and no identifier committed.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Xunit;

namespace NashaLib.Tests;

public class InfraSettingsFacts
{
    static string InfraPath(params string[] parts)
    {
        DirectoryInfo? dir = new(AppContext.BaseDirectory);
        while (
            dir is not null
            && !System.IO.Directory.Exists(
                Path.Combine(dir.FullName, "Infra", "modules")
            )
        )
        {
            dir = dir.Parent;
        }

        Assert.NotNull(dir);
        return Path.Combine(
            new[] { dir!.FullName, "Infra" }.Concat(parts).ToArray()
        );
    }

    static string Read(params string[] parts) =>
        File.ReadAllText(InfraPath(parts));

    [Theory]
    [InlineData("main.bicep")]
    [InlineData("modules", "cosmos.bicep")]
    [InlineData("modules", "storage.bicep")]
    public void OwnerPrincipalIdDefaultsToEmpty(params string[] file)
    {
        Assert.Matches(
            new Regex(
                @"^param ownerPrincipalId string = ''$",
                RegexOptions.Multiline
            ),
            Read(file)
        );
    }

    [Fact]
    public void MainPassesTheOwnerToBothModules()
    {
        string main = Read("main.bicep");

        Assert.Equal(
            2,
            Regex.Matches(main, @"ownerPrincipalId: ownerPrincipalId").Count
        );
    }

    [Fact]
    public void CosmosOwnerRoleIsConditionalAndScopedToTheDatabase()
    {
        string cosmos = Read("modules", "cosmos.bicep");
        string block = cosmos[
            cosmos.IndexOf("resource ownerDataRole", StringComparison.Ordinal)..
        ];

        Assert.Contains(
            "= if (!empty(ownerPrincipalId))",
            block,
            StringComparison.Ordinal
        );
        Assert.Contains(
            "scope: '${account.id}/dbs/${database.name}'",
            block,
            StringComparison.Ordinal
        );
        Assert.Contains(
            "guid(account.id, ownerPrincipalId, dataContributorRoleId)",
            block,
            StringComparison.Ordinal
        );
        Assert.Contains(
            "00000000-0000-0000-0000-000000000002",
            cosmos,
            StringComparison.Ordinal
        );
    }

    [Fact]
    public void StorageOwnerRoleIsConditionalAndScopedToTheAuditContainer()
    {
        string storage = Read("modules", "storage.bicep");
        string block = storage[
            storage.IndexOf(
                "resource ownerAuditRole",
                StringComparison.Ordinal
            )..
        ];

        Assert.Contains(
            "= if (!empty(ownerPrincipalId))",
            block,
            StringComparison.Ordinal
        );
        Assert.Contains(
            "scope: auditContainer",
            block,
            StringComparison.Ordinal
        );
        Assert.Contains(
            "principalType: 'User'",
            block,
            StringComparison.Ordinal
        );
        Assert.Contains(
            "guid(auditContainer.id, ownerPrincipalId, blobDataContributorRoleId)",
            block,
            StringComparison.Ordinal
        );
        Assert.Contains(
            "ba92f5b4-2d11-453d-a403-e96b0029c9fe",
            storage,
            StringComparison.Ordinal
        );
    }

    // Photos and PDFs go straight to the private `media` container through
    // short-lived SAS links.
    [Fact]
    public void TheMediaContainerIsPrivateAndTheAccountStaysKeyless()
    {
        string storage = Read("modules", "storage.bicep");
        string block = storage[
            storage.IndexOf(
                "resource mediaContainer",
                StringComparison.Ordinal
            )..
        ];
        block = block[..block.IndexOf("\n}\n", StringComparison.Ordinal)];

        Assert.Contains("name: 'media'", block, StringComparison.Ordinal);
        Assert.Contains(
            "publicAccess: 'None'",
            block,
            StringComparison.Ordinal
        );
        Assert.Contains(
            "allowSharedKeyAccess: false",
            storage,
            StringComparison.Ordinal
        );
        Assert.Contains(
            "allowBlobPublicAccess: false",
            storage,
            StringComparison.Ordinal
        );
    }

    [Fact]
    public void BlobCorsAllowsOnlyTheSitesOriginsAndOnlyWhatTheBlobSdkNeeds()
    {
        string storage = Read("modules", "storage.bicep");
        string rules = storage[
            storage.IndexOf("corsRules", StringComparison.Ordinal)..
        ];
        rules = rules[
            ..rules.IndexOf("maxAgeInSeconds", StringComparison.Ordinal)
        ];

        Assert.Contains(
            "allowedMethods: ['PUT', 'GET', 'HEAD', 'OPTIONS']",
            rules,
            StringComparison.Ordinal
        );
        Assert.Contains(
            "allowedOrigins: concat(mediaCorsOrigins, localhostOrigins)",
            rules,
            StringComparison.Ordinal
        );
        foreach (
            string header in new[] { "'x-ms-*'", "'content-type'", "'range'" }
        )
        {
            Assert.Contains(header, rules, StringComparison.Ordinal);
        }

        Assert.DoesNotContain("'*'", rules, StringComparison.Ordinal);
        Assert.DoesNotContain("'DELETE'", rules, StringComparison.Ordinal);
        Assert.DoesNotContain("'POST'", rules, StringComparison.Ordinal);
    }

    [Fact]
    public void TheEmailSenderIsOnTheSiteDomainAndTheOldDomainIsOffByDefault()
    {
        string main = Read("main.bicep");

        Assert.Contains(
            "environment == 'prod' ? extraDomainName : '${environment}.${extraDomainName}'",
            main,
            StringComparison.Ordinal
        );
        // Stage d of docs/guides/deploy.md section 5.3a is the defaults.
        Assert.Matches(
            new Regex(
                @"^param legacyEmailDomainName string = ''$",
                RegexOptions.Multiline
            ),
            main
        );
        Assert.Matches(
            new Regex(
                @"^param emailSenderOnNewDomain bool = true$",
                RegexOptions.Multiline
            ),
            main
        );
        Assert.DoesNotContain("zoneName: dnsZoneName\n    dkim", main);
    }

    [Fact]
    public void TheFunctionAppGetsTheAlarmEmailSettingsFromBicep()
    {
        string module = Read("modules", "functionApp.bicep");
        string main = Read("main.bicep");

        foreach (
            string setting in new[]
            {
                "Nasha__AlertMail__Sender",
                "Nasha__AlertMail__AcsEndpoint",
            }
        )
        {
            Assert.Contains(
                $"name: '{setting}'",
                module,
                StringComparison.Ordinal
            );
        }

        // The settings list is the app's whole list, so they must join it.
        Assert.Contains(
            "alertMailSettings",
            module[
                module.IndexOf(
                    "appSettings: concat(",
                    StringComparison.Ordinal
                )..
            ],
            StringComparison.Ordinal
        );
        Assert.Contains(
            "alertMailSender: deployPhase2 ? emailSenderExpected : ''",
            main,
            StringComparison.Ordinal
        );
        Assert.Contains(
            "alertMailAcsEndpoint: deployPhase2 ? emailEndpointExpected : ''",
            main,
            StringComparison.Ordinal
        );
    }

    [Fact]
    public void TheSiteOriginsComeFromTheDomainAndLocalhostIsOffUnlessAskedFor()
    {
        string main = Read("main.bicep");
        string storage = Read("modules", "storage.bicep");

        Assert.Contains(
            "['https://www.${dnsZoneName}', 'https://${dnsZoneName}']",
            main,
            StringComparison.Ordinal
        );
        // svnasha.com's origins join while extraDomainName is set (its default).
        Assert.Contains(
            "extraDomainLive ? ['https://www.${extraDomainName}', 'https://${extraDomainName}'] : []",
            main,
            StringComparison.Ordinal
        );
        Assert.Matches(
            new Regex(
                @"^param extraDomainName string = 'svnasha.com'$",
                RegexOptions.Multiline
            ),
            main
        );
        Assert.Matches(
            new Regex(
                @"^param extraApexValidationToken string = ''$",
                RegexOptions.Multiline
            ),
            main
        );
        Assert.Matches(
            new Regex(
                @"^param allowLocalhostMediaCors bool = false$",
                RegexOptions.Multiline
            ),
            main
        );
        Assert.Matches(
            new Regex(
                @"^param allowLocalhostCors bool = false$",
                RegexOptions.Multiline
            ),
            storage
        );
        Assert.Contains(
            "allowLocalhostCors ? ['http://localhost:7180'] : []",
            storage,
            StringComparison.Ordinal
        );
        Assert.DoesNotContain(
            "allowLocalhostMediaCors",
            Read("main.prod.bicepparam"),
            StringComparison.Ordinal
        );
    }

    // The user-delegation key behind every link comes with Storage Blob Data
    // Owner, which svnasha-fn already holds on the account.
    [Fact]
    public void TheFunctionsIdentityCanSignLinksWithoutANewRole()
    {
        string roles = Read("modules", "functionAppRoles.bicep");

        Assert.Contains(
            "storageBlobDataOwner: 'b7e6dc6d-f1e8-4753-8033-0f276bb0955b'",
            roles,
            StringComparison.Ordinal
        );
        Assert.Contains("scope: storage", roles, StringComparison.Ordinal);
        Assert.DoesNotContain(
            "listKeys",
            roles,
            StringComparison.OrdinalIgnoreCase
        );
    }

    [Fact]
    public void ProdParametersReadTheOwnerFromTheEnvironmentWithAnEmptyFallback()
    {
        Assert.Contains(
            "param ownerPrincipalId = readEnvironmentVariable('NASHA_OWNER_OBJECT_ID', '')",
            Read("main.prod.bicepparam"),
            StringComparison.Ordinal
        );
    }

    [Fact]
    public void NoIdentifierOfOursIsCommittedInTheOwnerFiles()
    {
        Regex uuid = new(
            @"[0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12}"
        );
        string[][] files = new[]
        {
            new[] { "main.bicep" },
            new[] { "modules", "cosmos.bicep" },
            new[] { "modules", "storage.bicep" },
        };

        foreach (string[] file in files)
        {
            // Only built-in role definition ids (named on a role line) may be
            // GUIDs; a subscription, tenant or object id may not.
            IEnumerable<string> strays = Read(file)
                .Split('\n')
                .Where(line =>
                    uuid.IsMatch(line)
                    && !line.Contains(
                        "role",
                        StringComparison.OrdinalIgnoreCase
                    )
                );
            Assert.Empty(strays);
        }

        Assert.DoesNotMatch(uuid, Read("main.prod.bicepparam"));
    }
}
