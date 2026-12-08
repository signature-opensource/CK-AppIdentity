using CK.Core;
using NUnit.Framework;
using Shouldly;
using System;
using System.Diagnostics;
using System.IO;
using System.Text.Json;
using System.Threading.Tasks;
using static CK.Testing.MonitorTestHelper;

namespace CK.AppIdentity.Tests;

/// <summary>
/// The "buildTransitive" targets of CK.AppIdentity are only imported through a package reference: these tests
/// build small projects in a temporary folder (outside this repository: its Directory.Build.props must not apply) that
/// import them by path.
/// </summary>
[TestFixture]
public class DevFolderTargetsTests
{
    static NormalizedPath TargetsPath => TestHelper.SolutionFolder.Combine( "CK.AppIdentity/buildTransitive/CK.AppIdentity.targets" );

    static void CreateProject( NormalizedPath folder, string name, string? partyProperty = "true", string? devFolderProperty = null, string program = "return 0;" )
    {
        var project = folder.AppendPart( name );
        Directory.CreateDirectory( project );
        File.WriteAllText( project.AppendPart( $"{name}.csproj" ), $"""
            <Project Sdk="Microsoft.NET.Sdk">
              <PropertyGroup>
                <OutputType>Exe</OutputType>
                <TargetFramework>net10.0</TargetFramework>
                {(partyProperty != null ? $"<CKAppIdentityParty>{partyProperty}</CKAppIdentityParty>" : "")}
                {(devFolderProperty != null ? $"<CKAppIdentityDevFolder>{devFolderProperty}</CKAppIdentityDevFolder>" : "")}
              </PropertyGroup>
              <Import Project="{TargetsPath.Path}" />
            </Project>
            """ );
        File.WriteAllText( project.AppendPart( "Program.cs" ), program );
    }

    static async Task BuildAsync( NormalizedPath project, string arguments = "" )
    {
        var info = new ProcessStartInfo( "dotnet", $"build \"{project.Path}\" -v q -nologo {arguments}" )
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false
        };
        using var p = Process.Start( info ).ShouldNotBeNull();
        var output = await p.StandardOutput.ReadToEndAsync();
        await p.WaitForExitAsync();
        p.ExitCode.ShouldBe( 0, output );
    }

    static NormalizedPath CreateRoot() => new NormalizedPath( Path.Combine( Path.GetTempPath(), "CKDevFolder-" + Guid.NewGuid().ToString( "N" ) ) );

    // A main checkout: a ".git" folder (its "HEAD" file is what the targets look for).
    static void CreateGitFolder( NormalizedPath root )
    {
        Directory.CreateDirectory( root.AppendPart( ".git" ) );
        File.WriteAllText( root.Combine( ".git/HEAD" ), "ref: refs/heads/main\n" );
    }

    [Test]
    [CancelAfter( 180000 )]
    public async Task the_parties_write_their_manifest_and_copy_the_scripts_in_the_Dev_folder_Async()
    {
        var root = CreateRoot();
        try
        {
            CreateGitFolder( root );
            CreateProject( root, "Party.Host" );
            CreateProject( root, "Tool", partyProperty: null );
            CreateProject( root, "NotAParty", partyProperty: "false" );
            foreach( var name in (string[])["Party.Host", "Tool", "NotAParty"] )
            {
                await BuildAsync( root.AppendPart( name ) );
            }

            var parties = root.Combine( "#Dev/Parties" );
            // No guess: an executable is a party only when CKAppIdentityParty is true (CK.AppHost sets it).
            File.Exists( parties.AppendPart( "Tool.json" ) ).ShouldBeFalse( "No CKAppIdentityParty: not a party." );
            File.Exists( parties.AppendPart( "NotAParty.json" ) ).ShouldBeFalse( "CKAppIdentityParty is false." );

            var manifest = JsonDocument.Parse( File.ReadAllText( parties.AppendPart( "Party.Host.json" ) ) ).RootElement;
            manifest.GetProperty( "ProjectPath" ).GetString().ShouldBe( root.AppendPart( "Party.Host" ).Path );
            var executable = manifest.GetProperty( "Executable" ).GetString().ShouldNotBeNull();
            File.Exists( executable ).ShouldBeTrue();
            File.Exists( manifest.GetProperty( "Dll" ).GetString() ).ShouldBeTrue();

            File.ReadAllText( root.Combine( "#Dev/Start.ps1" ) ).ShouldBe( File.ReadAllText( TargetsPath.RemoveLastPart().AppendPart( "Start.ps1" ) ) );
            // The "#Dev" folder is ignored by git: nothing to commit.
            File.ReadAllText( root.Combine( "#Dev/.gitignore" ) ).Trim().ShouldBe( "*" );
        }
        finally
        {
            TestHelper.CleanupFolder( root, ensureFolderAvailable: false );
        }
    }

    [Test]
    [CancelAfter( 180000 )]
    public async Task Start_ps1_starts_a_party_that_is_not_a_fleet_with_Windows_PowerShell_Async()
    {
        if( !OperatingSystem.IsWindows() ) Assert.Ignore( "Windows PowerShell (5.1) is the shell of a double-clicked script on Windows." );
        var root = CreateRoot();
        try
        {
            CreateGitFolder( root );
            CreateProject( root, "Party.Host" );
            await BuildAsync( root.AppendPart( "Party.Host" ) );
            // The party exits at once ("return 0;"): the script starts it, then reports that it stopped. Under its
            // Set-StrictMode, the arguments of a party without instance must not be $null (".Count" would throw).
            var info = new ProcessStartInfo( "powershell", $"-NoProfile -ExecutionPolicy Bypass -File \"{root.Combine( "#Dev/Start.ps1" ).Path}\" -SkipBuild -NoBrowser -Timeout 20" )
            {
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                RedirectStandardInput = true,
                UseShellExecute = false
            };
            using var p = Process.Start( info ).ShouldNotBeNull();
            var stdout = p.StandardOutput.ReadToEndAsync();
            var stderr = p.StandardError.ReadToEndAsync();
            await p.WaitForExitAsync();
            var output = await stdout + await stderr;
            output.ShouldNotContain( "Count", customMessage: output );
            output.ShouldContain( "Party.Host stopped", customMessage: output );
        }
        finally
        {
            TestHelper.CleanupFolder( root, ensureFolderAvailable: false );
        }
    }

    // A party that says it is ready (its "DevRunningStatus.json" in "#Dev/Store", as the DevRunningStatus feature writes
    // it), its client application served at '/' on an in process endpoint (its window shows it), then waits.
    const string _inProcessParty = """"
        using System.Diagnostics;
        using System.IO;
        using System.Threading;
        var p = Process.GetCurrentProcess();
        var root = Directory.GetCurrentDirectory();
        var store = Path.Combine( root, "..", "#Dev", "Store", "Party" );
        Directory.CreateDirectory( store );
        File.WriteAllText( Path.Combine( store, "DevRunningStatus.json" ),
            $$$"""
            { "ProcessId": {{{p.Id}}}, "ProcessStartTime": "{{{p.StartTime.ToUniversalTime():O}}}", "ContentRootPath": "{{{root.Replace( '\\', '/' )}}}",
              "Ready": true, "FullName": "Test/$Party/#Dev", "Http": { "DefaultUrl": "app://localhost" },
              "Clients": [ { "Name": "App", "RequestPath": "/", "Serving": true } ] }
            """ );
        Thread.Sleep( 120000 );
        """";

    [Test]
    [CancelAfter( 180000 )]
    public async Task Start_ps1_opens_no_browser_for_an_in_process_endpoint_Async()
    {
        if( !OperatingSystem.IsWindows() ) Assert.Ignore( "Windows PowerShell (5.1) is the shell of a double-clicked script on Windows." );
        var root = CreateRoot();
        try
        {
            CreateGitFolder( root );
            CreateProject( root, "Party.Host", program: _inProcessParty );
            await BuildAsync( root.AppendPart( "Party.Host" ) );
            var info = new ProcessStartInfo( "powershell", $"-NoProfile -ExecutionPolicy Bypass -File \"{root.Combine( "#Dev/Start.ps1" ).Path}\" -SkipBuild -Timeout 30" )
            {
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                RedirectStandardInput = true,
                UseShellExecute = false
            };
            using var p = Process.Start( info ).ShouldNotBeNull();
            var stdout = p.StandardOutput.ReadToEndAsync();
            var stderr = p.StandardError.ReadToEndAsync();
            // "Press Enter to stop the parties.": the stopped input ends the wait.
            p.StandardInput.Close();
            await p.WaitForExitAsync();
            var output = await stdout + await stderr;
            output.ShouldContain( "Party.Host (Test/$Party/#Dev) is ready.", customMessage: output );
            output.ShouldContain( "app://localhost/ is shown by the window of its party: no browser.", customMessage: output );
        }
        finally
        {
            TestHelper.CleanupFolder( root, ensureFolderAvailable: false );
        }
    }

    // An instance of a fleet ("--Instance=<n>") that says it is ready: the instances share their content root, each one
    // has its own running status (its party is "$Party-<n>").
    const string _fleetInstance = """"
        using System.Diagnostics;
        using System.IO;
        using System.Threading;
        var instance = args[0].Substring( "--Instance=".Length );
        var p = Process.GetCurrentProcess();
        var root = Directory.GetCurrentDirectory();
        var store = Path.Combine( root, "..", "#Dev", "Store", "Party-" + instance );
        Directory.CreateDirectory( store );
        File.WriteAllText( Path.Combine( store, "DevRunningStatus.json" ),
            $$$"""
            { "ProcessId": {{{p.Id}}}, "ProcessStartTime": "{{{p.StartTime.ToUniversalTime():O}}}", "ContentRootPath": "{{{root.Replace( '\\', '/' )}}}",
              "Ready": true, "FullName": "Test/$Party-{{{instance}}}/#Dev" }
            """ );
        Thread.Sleep( 120000 );
        """";

    [Test]
    [CancelAfter( 180000 )]
    public async Task Start_ps1_waits_for_each_instance_of_a_fleet_Async()
    {
        if( !OperatingSystem.IsWindows() ) Assert.Ignore( "Windows PowerShell (5.1) is the shell of a double-clicked script on Windows." );
        var root = CreateRoot();
        try
        {
            CreateGitFolder( root );
            CreateProject( root, "Party.Host", program: _fleetInstance );
            File.WriteAllText( root.Combine( "Party.Host/appsettings.json" ), """{ "InstanceCount": 2 }""" );
            await BuildAsync( root.AppendPart( "Party.Host" ) );
            var info = new ProcessStartInfo( "powershell", $"-NoProfile -ExecutionPolicy Bypass -File \"{root.Combine( "#Dev/Start.ps1" ).Path}\" -SkipBuild -NoBrowser -Timeout 30" )
            {
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                RedirectStandardInput = true,
                UseShellExecute = false
            };
            using var p = Process.Start( info ).ShouldNotBeNull();
            var stdout = p.StandardOutput.ReadToEndAsync();
            var stderr = p.StandardError.ReadToEndAsync();
            p.StandardInput.Close();
            await p.WaitForExitAsync();
            var output = await stdout + await stderr;
            // The two instances share their content root: one running status must not hide the other.
            output.ShouldContain( "Party.Host[1] (Test/$Party-1/#Dev) is ready.", customMessage: output );
            output.ShouldContain( "Party.Host[2] (Test/$Party-2/#Dev) is ready.", customMessage: output );
            output.ShouldNotContain( "Not ready", customMessage: output );
        }
        finally
        {
            TestHelper.CleanupFolder( root, ensureFolderAvailable: false );
        }
    }

    // Runs "#Dev/Start.ps1" with Windows PowerShell on Windows, PowerShell 7 elsewhere (the test is ignored without it).
    // Its input is closed: "Press Enter to stop the parties." ends at once.
    static async Task<(string Output, int ExitCode)> RunStartAsync( NormalizedPath root, string arguments, Action<ProcessStartInfo>? configure = null )
    {
        var script = root.Combine( "#Dev/Start.ps1" ).Path;
        var info = OperatingSystem.IsWindows()
                    ? new ProcessStartInfo( "powershell", $"-NoProfile -ExecutionPolicy Bypass -File \"{script}\" {arguments}" )
                    : new ProcessStartInfo( "pwsh", $"-NoProfile -File \"{script}\" {arguments}" );
        info.RedirectStandardOutput = true;
        info.RedirectStandardError = true;
        info.RedirectStandardInput = true;
        info.UseShellExecute = false;
        configure?.Invoke( info );
        Process? started = null;
        try { started = Process.Start( info ); } catch( System.ComponentModel.Win32Exception ) { }
        if( started == null ) Assert.Ignore( "PowerShell 7 (pwsh) is not installed: \"dotnet tool install --global PowerShell\"." );
        using var p = started;
        var stdout = p.StandardOutput.ReadToEndAsync();
        var stderr = p.StandardError.ReadToEndAsync();
        p.StandardInput.Close();
        await p.WaitForExitAsync();
        return (await stdout + await stderr, p.ExitCode);
    }

    // A party that says it is ready, then waits for Ctrl+C, the SIGINT signal outside Windows (Console.CancelKeyPress):
    // it writes "stopped" in its folder before it exits, so that a test sees a graceful stop, not a kill.
    const string _interruptibleParty = """"
        using System;
        using System.Diagnostics;
        using System.IO;
        using System.Threading;
        var p = Process.GetCurrentProcess();
        var root = Directory.GetCurrentDirectory();
        var store = Path.Combine( root, "..", "#Dev", "Store", "Party" );
        Directory.CreateDirectory( store );
        using var stop = new ManualResetEventSlim();
        Console.CancelKeyPress += ( _, e ) => { e.Cancel = true; File.WriteAllText( Path.Combine( root, "stopped" ), "SIGINT" ); stop.Set(); };
        File.WriteAllText( Path.Combine( store, "DevRunningStatus.json" ),
            $$$"""
            { "ProcessId": {{{p.Id}}}, "ProcessStartTime": "{{{p.StartTime.ToUniversalTime():O}}}", "ContentRootPath": "{{{root.Replace( '\\', '/' )}}}",
              "Ready": true, "FullName": "Test/$Party/#Dev", "Http": { "DefaultUrl": "http://localhost:5999" } }
            """ );
        stop.Wait( 120000 );
        """";

    // No URL opener (no xdg-open): the PATH of Start.ps1 holds only the commands it and pwsh need, and neither WSL nor
    // $BROWSER is there.
    static void WithoutUrlOpener( NormalizedPath root, ProcessStartInfo info )
    {
        var bin = root.AppendPart( "bin" );
        Directory.CreateDirectory( bin );
        foreach( var tool in (string[])["dotnet", "kill", "pwsh"] )
        {
            string? found = null;
            foreach( var folder in (Environment.GetEnvironmentVariable( "PATH" ) ?? "").Split( Path.PathSeparator ) )
            {
                var candidate = Path.Combine( folder, tool );
                if( File.Exists( candidate ) ) { found = candidate; break; }
            }
            if( found == null ) Assert.Ignore( $"'{tool}' is not on the PATH." );
            File.CreateSymbolicLink( bin.AppendPart( tool ), found );
        }
        info.Environment["PATH"] = bin.Path;
        info.Environment.Remove( "WSL_DISTRO_NAME" );
        info.Environment.Remove( "BROWSER" );
    }

    [Test]
    [CancelAfter( 180000 )]
    public async Task Start_ps1_prints_the_url_when_no_browser_can_be_opened_Async()
    {
        if( OperatingSystem.IsWindows() ) Assert.Ignore( "Windows always opens a URL with its default browser." );
        var root = CreateRoot();
        try
        {
            CreateGitFolder( root );
            CreateProject( root, "Party.Host", program: _interruptibleParty );
            await BuildAsync( root.AppendPart( "Party.Host" ) );
            var (output, exitCode) = await RunStartAsync( root, "-SkipBuild -Timeout 30", info => WithoutUrlOpener( root, info ) );
            output.ShouldContain( "No browser can be opened here: open http://localhost:5999.", customMessage: output );
            output.ShouldContain( "The parties are stopped.", customMessage: output );
            exitCode.ShouldBe( 0, output );
        }
        finally
        {
            TestHelper.CleanupFolder( root, ensureFolderAvailable: false );
        }
    }

    [Test]
    [CancelAfter( 180000 )]
    public async Task Start_ps1_opens_the_url_with_the_first_BROWSER_command_that_exists_Async()
    {
        if( OperatingSystem.IsWindows() ) Assert.Ignore( "Windows always opens a URL with its default browser." );
        var root = CreateRoot();
        try
        {
            CreateGitFolder( root );
            CreateProject( root, "Party.Host", program: _interruptibleParty );
            await BuildAsync( root.AppendPart( "Party.Host" ) );
            // A browser that writes its arguments in a file.
            var browser = root.AppendPart( "browser.sh" );
            File.WriteAllText( browser, $"#!/bin/sh\necho \"$@\" > \"{root.AppendPart( "opened" ).Path}\"\n" );
            if( !OperatingSystem.IsWindows() ) File.SetUnixFileMode( browser, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute );
            var (output, exitCode) = await RunStartAsync( root, "-SkipBuild -Timeout 30", info =>
            {
                WithoutUrlOpener( root, info );
                // The first command doesn't exist: the second one is used, "%s" is the URL.
                info.Environment["BROWSER"] = $"no-such-browser:{browser.Path} --new-tab %s";
            } );
            exitCode.ShouldBe( 0, output );
            File.ReadAllText( root.AppendPart( "opened" ) ).Trim().ShouldBe( "--new-tab http://localhost:5999" );
        }
        finally
        {
            TestHelper.CleanupFolder( root, ensureFolderAvailable: false );
        }
    }

    [Test]
    [CancelAfter( 180000 )]
    public async Task Start_ps1_stops_its_parties_with_SIGINT_outside_Windows_Async()
    {
        if( OperatingSystem.IsWindows() ) Assert.Ignore( "On Windows, Ctrl+C is sent to the console of a party (the tests above, with Windows PowerShell)." );
        var root = CreateRoot();
        try
        {
            CreateGitFolder( root );
            CreateProject( root, "Party.Host", program: _interruptibleParty );
            await BuildAsync( root.AppendPart( "Party.Host" ) );
            var (output, exitCode) = await RunStartAsync( root, "-SkipBuild -NoBrowser -Timeout 30" );
            output.ShouldContain( "Party.Host (Test/$Party/#Dev) is ready.", customMessage: output );
            output.ShouldContain( "The parties are stopped.", customMessage: output );
            output.ShouldNotContain( "didn't stop", customMessage: output );
            exitCode.ShouldBe( 0, output );
            // Stopped by the signal (its handler ran), not killed.
            File.ReadAllText( root.Combine( "Party.Host/stopped" ) ).ShouldBe( "SIGINT" );
        }
        finally
        {
            TestHelper.CleanupFolder( root, ensureFolderAvailable: false );
        }
    }

    [Test]
    [CancelAfter( 180000 )]
    public async Task Start_ps1_starts_the_binaries_of_its_own_build_Async()
    {
        var root = CreateRoot();
        try
        {
            CreateGitFolder( root );
            // A previous build in another configuration (CKli builds Release, Start.ps1 builds Debug): its manifest names
            // a binary that exits at once.
            CreateProject( root, "Party.Host" );
            await BuildAsync( root.AppendPart( "Party.Host" ), "-c Release" );
            File.WriteAllText( root.Combine( "Party.Host/Program.cs" ), _interruptibleParty );
            var (output, exitCode) = await RunStartAsync( root, "-NoBrowser -Timeout 30" );
            output.ShouldContain( "Party.Host (Test/$Party/#Dev) is ready.", customMessage: output );
            output.ShouldContain( "The parties are stopped.", customMessage: output );
            exitCode.ShouldBe( 0, output );
        }
        finally
        {
            TestHelper.CleanupFolder( root, ensureFolderAvailable: false );
        }
    }

    [Test]
    [CancelAfter( 120000 )]
    public async Task in_a_submodule_or_a_linked_worktree_the_Dev_folder_is_in_it_Async()
    {
        var root = CreateRoot();
        try
        {
            // A main checkout that contains a submodule (a ".git" file): the closest one is the solution.
            CreateGitFolder( root );
            var sub = root.AppendPart( "Sub" );
            Directory.CreateDirectory( sub );
            File.WriteAllText( sub.AppendPart( ".git" ), "gitdir: ../.git/modules/Sub\n" );
            CreateProject( sub, "Party.Host" );
            await BuildAsync( sub.AppendPart( "Party.Host" ) );
            File.Exists( sub.Combine( "#Dev/Parties/Party.Host.json" ) ).ShouldBeTrue();
            Directory.Exists( root.AppendPart( "#Dev" ) ).ShouldBeFalse();
        }
        finally
        {
            TestHelper.CleanupFolder( root, ensureFolderAvailable: false );
        }
    }

    [Test]
    [CancelAfter( 120000 )]
    public async Task outside_a_git_working_folder_or_with_the_opt_out_nothing_is_written_Async()
    {
        var root = CreateRoot();
        try
        {
            CreateProject( root, "Party.Host" );
            await BuildAsync( root.AppendPart( "Party.Host" ) );
            Directory.Exists( root.AppendPart( "#Dev" ) ).ShouldBeFalse();

            CreateGitFolder( root );
            CreateProject( root, "OptOut.Host", devFolderProperty: "false" );
            await BuildAsync( root.AppendPart( "OptOut.Host" ) );
            Directory.Exists( root.AppendPart( "#Dev" ) ).ShouldBeFalse();
        }
        finally
        {
            TestHelper.CleanupFolder( root, ensureFolderAvailable: false );
        }
    }
}
