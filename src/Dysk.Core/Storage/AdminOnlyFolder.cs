using System.Security.AccessControl;
using System.Security.Principal;

namespace Dysk.Core.Storage;

/// <summary>
/// Locks a folder so only Administrators and SYSTEM can change what's in it; Users can read.
/// Dysk runs as admin and acts on processes per rules.json, so that file must not be writable by
/// non-admin programs (they could otherwise make Dysk end or pause processes on their behalf).
/// </summary>
public static class AdminOnlyFolder
{
    private static readonly SecurityIdentifier Admins = new(WellKnownSidType.BuiltinAdministratorsSid, null);
    private static readonly SecurityIdentifier System = new(WellKnownSidType.LocalSystemSid, null);
    private static readonly SecurityIdentifier Users = new(WellKnownSidType.BuiltinUsersSid, null);
    private const InheritanceFlags All = InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit;

    /// <returns>False if the folder could not be secured (then don't trust its contents).</returns>
    public static bool Secure(string dir)
    {
        try
        {
            var di = Directory.CreateDirectory(dir);
            bool elevated = new WindowsPrincipal(WindowsIdentity.GetCurrent()).IsInRole(WindowsBuiltInRole.Administrator);

            // Owner first: whoever owns it can always rewrite permissions. Only possible when elevated.
            if (elevated) SetOwner(di);

            var sec = new DirectorySecurity();
            sec.SetAccessRuleProtection(isProtected: true, preserveInheritance: false);
            sec.AddAccessRule(new FileSystemAccessRule(System, FileSystemRights.FullControl, All, PropagationFlags.None, AccessControlType.Allow));
            sec.AddAccessRule(new FileSystemAccessRule(Admins, FileSystemRights.FullControl, All, PropagationFlags.None, AccessControlType.Allow));
            sec.AddAccessRule(new FileSystemAccessRule(Users, FileSystemRights.ReadAndExecute, All, PropagationFlags.None, AccessControlType.Allow));
            di.SetAccessControl(sec);

            // Anything already inside (possibly planted) drops its own permissions and inherits the above.
            foreach (var f in di.EnumerateFiles("*", SearchOption.AllDirectories))
            {
                if (elevated) SetOwner(f);
                var fs = new FileSecurity();
                fs.SetAccessRuleProtection(isProtected: false, preserveInheritance: false);
                f.SetAccessControl(fs);
            }

            return !elevated || Admins.Equals(di.GetAccessControl().GetOwner(typeof(SecurityIdentifier)));
        }
        catch (Exception e) when (e is UnauthorizedAccessException or IOException or InvalidOperationException or PrivilegeNotHeldException)
        {
            return false;
        }
    }

    private static void SetOwner(FileSystemInfo item)
    {
        if (item is DirectoryInfo d) { var s = new DirectorySecurity(); s.SetOwner(Admins); d.SetAccessControl(s); }
        else if (item is FileInfo f) { var s = new FileSecurity(); s.SetOwner(Admins); f.SetAccessControl(s); }
    }
}
