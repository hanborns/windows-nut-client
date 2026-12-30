using System.Security.AccessControl;
using System.Security.Principal;

namespace NutClient.Service;

/// <summary>%ProgramData%\NutClient, accessible to SYSTEM and administrators only.</summary>
public sealed class DataDirectory
{
    private static readonly SecurityIdentifier LocalSystem = new(WellKnownSidType.LocalSystemSid, null);
    private static readonly SecurityIdentifier Admins = new(WellKnownSidType.BuiltinAdministratorsSid, null);

    public DataDirectory(ServiceOptions options, ILogger<DataDirectory> log)
    {
        Root = options.DataDirectory;
        if (options.ProtectDataDirectory) Protect(log);
        else Directory.CreateDirectory(Root);
    }

    public string Root { get; }
    public string PathOf(string file) => Path.Combine(Root, file);

    private void Protect(ILogger log)
    {
        var info = new DirectoryInfo(Root);
        if (info.Exists)
        {
            // Every user may create folders in ProgramData. Do not trust one that somebody else put there.
            var owner = info.GetAccessControl().GetOwner(typeof(SecurityIdentifier));
            var trusted = (LocalSystem.Equals(owner) || Admins.Equals(owner)) && !info.Attributes.HasFlag(FileAttributes.ReparsePoint);
            if (!trusted)
            {
                var aside = $"{Root}.untrusted-{Guid.NewGuid():N}";
                log.LogWarning("{Dir} belongs to {Owner} and is moved to {Aside}", Root, owner, aside);
                Directory.Move(Root, aside);
            }
        }

        var security = new DirectorySecurity();
        security.SetAccessRuleProtection(isProtected: true, preserveInheritance: false);
        security.SetOwner(Admins);
        foreach (var sid in new[] { LocalSystem, Admins })
            security.AddAccessRule(new FileSystemAccessRule(sid, FileSystemRights.FullControl,
                InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit, PropagationFlags.None, AccessControlType.Allow));

        info = new DirectoryInfo(Root);
        if (info.Exists) info.SetAccessControl(security);
        else info.Create(security);
    }
}
