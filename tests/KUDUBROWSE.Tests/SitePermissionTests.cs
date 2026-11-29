// The tests for the site permissions page: names in everyday words, sites shown and grouped, one site picked out.
using System;
using System.Collections.Generic;
using System.Linq;
using Kudubrowse.Core;

namespace Kudubrowse.Tests
{
    public static class SitePermissionTests
    {
        /// <summary>Runs these tests.</summary>
        public static void Run(Action<string, Action> test)
        {
            test("Site permissions: everyday names, sites shown without their scheme, grouped and in order", Grouped);
            test("Site permissions: one site picked out with its other names; damaged answers left out", OneSite);
        }

        private static void Equal<T>(T expected, T actual, string what)
        {
            if (!EqualityComparer<T>.Default.Equals(expected, actual)) throw new Exception($"{what}: expected \"{expected}\", got \"{actual}\"");
        }

        private static void Check(bool condition, string what)
        {
            if (!condition) throw new Exception(what);
        }

        private static SitePermission P(string origin, string kind, bool allowed) => new SitePermission { Origin = origin, Kind = kind, Allowed = allowed };

        private static void Grouped()
        {
            Equal("Camera", SitePermissions.Name("Camera"), "the camera");
            Equal("Your location", SitePermissions.Name("Geolocation"), "where you are");
            Equal("Reading what you copied", SitePermissions.Name("clipboardread"), "names found whatever the letters' case");
            Equal("Something else", SitePermissions.Name("SomethingNew"), "a kind the browser doesn't know yet");
            Check(SitePermissions.Order("Camera") < SitePermissions.Order("Notifications") && SitePermissions.Order("Whatever") > SitePermissions.Order("OtherSensors"), "the usual order, unknown kinds last");

            Equal("meet.example.com", SitePermissions.Site("https://meet.example.com"), "no scheme");
            Equal("meet.example.com", SitePermissions.Site("https://meet.example.com:443/"), "no usual port");
            Equal("127.0.0.1:8080", SitePermissions.Site("http://127.0.0.1:8080"), "another port is shown");
            Equal("https://a.example.com", SitePermissions.Normal("HTTPS://A.Example.com/"), "one way of writing a site");

            var groups = SitePermissions.Group(new[]
            {
                P("https://www.zoo.org", "Notifications", false),
                P("https://meet.example.com/", "Microphone", true),
                P("https://meet.example.com", "Camera", true),
                P("http://news.example.com", "Geolocation", false),
                P("https://example.com", "Notifications", true),
                P("https://meet.example.com", "Microphone", false) // the same thing again: the last answer counts
            });
            Equal("example.com, meet.example.com, news.example.com, www.zoo.org", string.Join(", ", groups.Select(g => g.Site)), "sites in order, by their main name");
            var meet = groups[1];
            Equal("Camera, Microphone", string.Join(", ", meet.Permissions.Select(p => SitePermissions.Name(p.Kind))), "a site written two ways is one site, in the usual order");
            Check(meet.Permissions[0].Allowed && !meet.Permissions[1].Allowed, "the last answer counts");
            Equal("Allowed: Camera · Blocked: Microphone", SitePermissions.Summary(meet), "the line about a site");
            Check(groups[2].NotSecure && !groups[1].NotSecure, "a site without https is marked");
            Equal("Blocked: Your location", SitePermissions.Summary(groups[2]), "only blocked");
            Equal("https://meet.example.com/", meet.Origin, "the engine's own name for the site is kept, to change its answers");
        }

        private static void OneSite()
        {
            var all = new[]
            {
                P("https://mail.example.co.uk", "Notifications", true),
                P("https://example.co.uk", "Camera", false),
                P("https://other.co.uk", "Camera", true),
                P("", "Camera", true),
                null,
                P("   ", "Microphone", true)
            };
            var one = SitePermissions.Group(all, "www.example.co.uk");
            Equal("example.co.uk, mail.example.co.uk", string.Join(", ", one.Select(g => g.Site)), "the site with its other names, not another site");
            Equal(2, SitePermissions.Group(all, "http://example.co.uk:8080/page").Count, "picked out by an address too");
            Equal(3, SitePermissions.Group(all).Count, "answers without a site are left out");
            Equal(0, SitePermissions.Group(null).Count, "nothing at all");
            Equal(0, SitePermissions.Group(all, "nowhere.example.org").Count, "a site that asked for nothing");
        }
    }
}
