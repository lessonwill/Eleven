using Microsoft.Win32;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Runtime.InteropServices;

namespace Eleven;

// Both distributions have the same payload. Leave NSIS, shortcuts, user files and
// %LOCALAPPDATA%\Eleven in place. Stage on the target volume for atomic file swaps.
internal sealed class UpdateFiles(string root, Guid id)
{
    internal const string Program="Eleven.exe";
    internal static readonly string[] Payload=[
        "LICENSE","README.md","connection.example.json","Markdig-LICENSE.txt",
        "microsoft.netcore.app.runtime.win-x64-LICENSE.txt",
        "microsoft.netcore.app.runtime.win-x64-THIRD-PARTY-NOTICES.txt",
        "microsoft.windowsdesktop.app.runtime.win-x64-LICENSE.txt",Program
    ];
    internal string Root {get;}=root;
    internal Guid Id {get;}=id;
    internal string Work=>Path.Combine(Root,".eleven-update-"+Id.ToString("N"));
    internal string Helper=>Path.Combine(Work,Program);
    internal string AppPath=>Path.Combine(Root,Program);
    internal string Archive=>Path.Combine(Work,"payload.zip");
    string Staged=>Path.Combine(Work,"new");
    string Backup=>Path.Combine(Work,"old");

    internal void Create()
    {
        if(Directory.Exists(Work))throw new IOException();
        Directory.CreateDirectory(Work);
        EnsurePlain(Work);
    }

    // WIN32_FIND_DATAW.dwReserved0 contains the tag for a reparse point.
    [StructLayout(LayoutKind.Explicit,Size=592)]
    struct FindData
    {
        [FieldOffset(36)] public uint Tag;
    }
    [DllImport("kernel32.dll",CharSet=CharSet.Unicode,ExactSpelling=true)]
    static extern IntPtr FindFirstFileW(string path,out FindData data);
    [DllImport("kernel32.dll")]
    static extern bool FindClose(IntPtr handle);

    // Allow only IO_REPARSE_TAG_CLOUD and its 15 variants. A synced OneDrive
    // file can acquire this tag at any time, including during a download.
    internal static bool CloudTag(uint tag)=>(tag & 0xFFFF0FFFu)==0x9000001Au;
    static void EnsurePlain(string path)
    {
        if((File.GetAttributes(path)&FileAttributes.ReparsePoint)==0)return;
        var handle=FindFirstFileW(path,out var data);
        if(handle==new IntPtr(-1))throw new IOException();
        FindClose(handle);
        if(!CloudTag(data.Tag))throw new InvalidDataException();
    }

    internal static void CheckEntries(ZipArchive zip)
    {
        var expected=new HashSet<string>(Payload,StringComparer.Ordinal);
        long total=0;
        foreach(var entry in zip.Entries)
        {
            if(!expected.Remove(entry.FullName) || entry.Length<=0 || entry.Length>ElevenRelease.MaxZip ||
                (total+=entry.Length)>ElevenRelease.MaxZip || ((entry.ExternalAttributes>>16)&0xF000)==0xA000 ||
                (entry.ExternalAttributes&(int)FileAttributes.ReparsePoint)!=0)
                throw new InvalidDataException();
        }
        if(expected.Count!=0)throw new InvalidDataException();
    }

    internal static Version BinaryVersion(string path)
    {
        var info=FileVersionInfo.GetVersionInfo(path);
        if(info.ProductName!="Eleven" || info.FilePrivatePart!=0)throw new InvalidDataException();
        return new(info.FileMajorPart,info.FileMinorPart,info.FileBuildPart);
    }

    readonly Dictionary<string,string> hashes=new();
    internal void Prepare(Version version,string digest)
    {
        EnsurePlain(Work);
        EnsurePlain(Archive);
        using var stream=File.OpenRead(Archive);
        if(stream.Length>ElevenRelease.MaxZip || !Convert.ToHexString(SHA256.HashData(stream)).Equals(digest,StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException();
        stream.Position=0;
        using var zip=new ZipArchive(stream,ZipArchiveMode.Read);
        CheckEntries(zip);
        Directory.CreateDirectory(Staged);
        Directory.CreateDirectory(Backup);
        EnsurePlain(Staged);
        EnsurePlain(Backup);
        foreach(var entry in zip.Entries)
        {
            string path=Path.Combine(Staged,entry.FullName);
            using var input=entry.Open();
            using var output=new FileStream(path,FileMode.CreateNew,FileAccess.ReadWrite,FileShare.None);
            var buffer=new byte[81920];
            int read;
            while((read=input.Read(buffer))>0)
            {
                if(output.Length+read>entry.Length)throw new InvalidDataException();
                output.Write(buffer,0,read);
            }
            if(output.Length!=entry.Length)throw new InvalidDataException();
            output.Position=0;
            hashes.Add(entry.FullName,Convert.ToHexString(SHA256.HashData(output)));
        }
        if(BinaryVersion(Path.Combine(Staged,Program))!=version)throw new InvalidDataException();
    }

    const string Registration=@"Software\Microsoft\Windows\CurrentVersion\Uninstall\lessonwill.Eleven";
    RegistryKey? InstalledRegistration()
    {
        if(!File.Exists(Path.Combine(Root,"Uninstall.exe")))return null;
        using var currentUser=RegistryKey.OpenBaseKey(RegistryHive.CurrentUser,RegistryView.Registry32);
        using var key=currentUser.OpenSubKey(Registration);
        if(key?.GetValue("InstallLocation") is not string dir ||
            !string.Equals(Path.TrimEndingDirectorySeparator(dir),Path.TrimEndingDirectorySeparator(Root),StringComparison.OrdinalIgnoreCase))
            return null;
        return currentUser.OpenSubKey(Registration,true)??throw new IOException();
    }

    readonly List<string> changed=[];
    string? previousVersion;
    // Windows can briefly keep the previous image locked after the process exits.
    static void WithFileRetry(Action operation)
    {
        for(int attempt=0;;attempt++)
        {
            try { operation(); return; }
            catch(Exception ex) when(attempt<40 && ex is IOException or UnauthorizedAccessException)
            {
                Thread.Sleep(250);
            }
        }
    }

    internal void Apply(Version version)
    {
        using var registration=InstalledRegistration();
        // A single-file copy in a mixed-use folder must not replace unrelated documents.
        bool fullInstall=registration!=null || Payload.All(name=>File.Exists(Path.Combine(Root,name)));
        foreach(var name in Payload)
        {
            if(!fullInstall && name!=Program)continue;
            string file=Path.Combine(Root,name), staged=Path.Combine(Staged,name);
            EnsurePlain(staged);
            using(var stagedFile=File.OpenRead(staged))
                if(Convert.ToHexString(SHA256.HashData(stagedFile))!=hashes[name])throw new InvalidDataException();
            if(File.Exists(file))
            {
                EnsurePlain(file);
                WithFileRetry(()=>File.Replace(staged,file,Path.Combine(Backup,name)));
            }
            else File.Move(staged,file);
            changed.Add(name);
            using var installed=File.OpenRead(file);
            if(Convert.ToHexString(SHA256.HashData(installed))!=hashes[name])throw new InvalidDataException();
        }
        if(registration!=null)
        {
            previousVersion=registration.GetValue("DisplayVersion") as string;
            registration.SetValue("DisplayVersion",version.ToString());
        }
    }

    internal void Restore()
    {
        foreach(var name in changed.AsEnumerable().Reverse())
        {
            string old=Path.Combine(Backup,name),file=Path.Combine(Root,name);
            if(File.Exists(old))WithFileRetry(()=>File.Move(old,file,true));
            else WithFileRetry(()=>File.Delete(file));
        }
        if(previousVersion!=null)
        {
            using var registration=InstalledRegistration();
            registration?.SetValue("DisplayVersion",previousVersion);
        }
    }

    internal void Cleanup()
    {
        // Never recurse through arbitrary contents of a portable app directory.
        try
        {
            if(!Directory.Exists(Work))return;
            EnsurePlain(Work);
            foreach(string dir in new[]{Staged,Backup})
            {
                if(!Directory.Exists(dir))continue;
                EnsurePlain(dir);
                foreach(string name in Payload)File.Delete(Path.Combine(dir,name));
                Directory.Delete(dir);
            }
            File.Delete(Archive);
            File.Delete(Helper);
            Directory.Delete(Work);
        }
        catch(Exception e) when(e is IOException or UnauthorizedAccessException or InvalidDataException) { }
    }
}
