using System.Security.AccessControl;
using System.Security.Principal;

namespace FanControl.Service;

/// <summary>
/// Locks down %ProgramData%\nbfc-win. By default ProgramData lets standard users create files in
/// subfolders, which would let any user drop a config whose register writes the SYSTEM service
/// applies to the EC. Only SYSTEM and Administrators may write; Users may read.
/// </summary>
internal static class SecureDataDirectory
{
    public static void Ensure(string directory)
    {
        Directory.CreateDirectory(directory);

        var system = new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null);
        var admins = new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null);
        var users = new SecurityIdentifier(WellKnownSidType.BuiltinUsersSid, null);
        const InheritanceFlags inherit = InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit;

        var security = new DirectorySecurity();
        security.SetAccessRuleProtection(isProtected: true, preserveInheritance: false);
        security.SetOwner(admins);
        security.AddAccessRule(new FileSystemAccessRule(system, FileSystemRights.FullControl, inherit, PropagationFlags.None, AccessControlType.Allow));
        security.AddAccessRule(new FileSystemAccessRule(admins, FileSystemRights.FullControl, inherit, PropagationFlags.None, AccessControlType.Allow));
        security.AddAccessRule(new FileSystemAccessRule(users, FileSystemRights.ReadAndExecute, inherit, PropagationFlags.None, AccessControlType.Allow));
        new DirectoryInfo(directory).SetAccessControl(security);

        // Anything created before the lock-down (possibly by a standard user) gets reset to the inherited ACL.
        foreach (var entry in new DirectoryInfo(directory).EnumerateFileSystemInfos("*", SearchOption.AllDirectories))
        {
            if (entry is DirectoryInfo dir)
            {
                var ds = new DirectorySecurity();
                ds.SetOwner(admins);
                ds.SetAccessRuleProtection(isProtected: false, preserveInheritance: false);
                dir.SetAccessControl(ds);
            }
            else if (entry is FileInfo file)
            {
                var fs = new FileSecurity();
                fs.SetOwner(admins);
                fs.SetAccessRuleProtection(isProtected: false, preserveInheritance: false);
                file.SetAccessControl(fs);
            }
        }
    }
}
