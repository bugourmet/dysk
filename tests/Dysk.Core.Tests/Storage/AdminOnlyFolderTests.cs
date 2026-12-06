using System.Security.AccessControl;
using System.Security.Principal;
using Dysk.Core.Storage;
using Dysk.Tests.Support;
using Xunit;

namespace Dysk.Core.Tests.Storage;

public sealed class AdminOnlyFolderTests : IDisposable
{
    private const FileSystemRights Writes = FileSystemRights.WriteData | FileSystemRights.AppendData | FileSystemRights.Delete
        | FileSystemRights.DeleteSubdirectoriesAndFiles | FileSystemRights.ChangePermissions | FileSystemRights.TakeOwnership
        | FileSystemRights.WriteAttributes | FileSystemRights.WriteExtendedAttributes;

    private static readonly SecurityIdentifier[] NonAdmins =
    [
        new(WellKnownSidType.BuiltinUsersSid, null), new(WellKnownSidType.AuthenticatedUserSid, null),
        new(WellKnownSidType.WorldSid, null), new(WellKnownSidType.InteractiveSid, null),
        WindowsIdentity.GetCurrent().User!,
    ];

    private readonly string _dir = Path.Combine(Path.GetTempPath(), "dysk-acl-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        // give ourselves control back so cleanup works when tests run without admin
        if (Directory.Exists(_dir))
        {
            var me = WindowsIdentity.GetCurrent().User!;
            var sec = new DirectorySecurity();
            sec.SetAccessRuleProtection(false, false);
            sec.AddAccessRule(new FileSystemAccessRule(me, FileSystemRights.FullControl, InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit, PropagationFlags.None, AccessControlType.Allow));
            new DirectoryInfo(_dir).SetAccessControl(sec);
            foreach (var f in Directory.GetFiles(_dir))
            {
                var fs = new FileSecurity();
                fs.SetAccessRuleProtection(false, false);
                new FileInfo(f).SetAccessControl(fs);
            }
        }
        TempDir.Delete(_dir);
    }

    private static IEnumerable<FileSystemAccessRule> Rules(FileSystemSecurity s) =>
        s.GetAccessRules(true, true, typeof(SecurityIdentifier)).Cast<FileSystemAccessRule>();

    [Fact]
    public void New_folder_is_writable_only_by_admins_and_system()
    {
        Assert.True(AdminOnlyFolder.Secure(_dir));

        var sec = new DirectoryInfo(_dir).GetAccessControl();
        Assert.True(sec.AreAccessRulesProtected); // nothing inherited from the parent
        var rules = Rules(sec).ToList();
        Assert.Contains(rules, r => r.IdentityReference.Equals(new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null)) && r.FileSystemRights.HasFlag(FileSystemRights.FullControl));
        Assert.Contains(rules, r => r.IdentityReference.Equals(new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null)) && r.FileSystemRights.HasFlag(FileSystemRights.FullControl));
        Assert.DoesNotContain(rules, r => r.AccessControlType == AccessControlType.Allow && NonAdmins.Contains(r.IdentityReference) && (r.FileSystemRights & Writes) != 0);
        Assert.Contains(rules, r => r.IdentityReference.Equals(new SecurityIdentifier(WellKnownSidType.BuiltinUsersSid, null)) && r.FileSystemRights.HasFlag(FileSystemRights.Read));
    }

    [Fact]
    public void Planted_file_loses_its_own_write_permissions()
    {
        Directory.CreateDirectory(_dir);
        var file = Path.Combine(_dir, "rules.json");
        File.WriteAllText(file, "{}");
        var open = new FileSecurity();
        open.AddAccessRule(new FileSystemAccessRule(new SecurityIdentifier(WellKnownSidType.WorldSid, null), FileSystemRights.FullControl, AccessControlType.Allow));
        new FileInfo(file).SetAccessControl(open);

        Assert.True(AdminOnlyFolder.Secure(_dir));

        var sec = new FileInfo(file).GetAccessControl();
        Assert.False(sec.AreAccessRulesProtected);
        Assert.Empty(sec.GetAccessRules(true, false, typeof(SecurityIdentifier)).Cast<FileSystemAccessRule>()); // only inherited rules left
        Assert.DoesNotContain(Rules(sec), r => r.AccessControlType == AccessControlType.Allow && NonAdmins.Contains(r.IdentityReference) && (r.FileSystemRights & Writes) != 0);
    }
}
