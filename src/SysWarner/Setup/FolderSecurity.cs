using System.Security.AccessControl;
using System.Security.Principal;

namespace SysWarner.Setup;

/// <summary>
/// The service runs as LocalSystem from wherever the exe sits. If a non-admin can replace the exe
/// (e.g. it lives in Downloads), that is a privilege-escalation hole. This finds such cases.
/// </summary>
internal static class FolderSecurity
{
    private const FileSystemRights GenericAll = (FileSystemRights)0x10000000;
    private const FileSystemRights GenericWrite = (FileSystemRights)0x40000000;

    private const FileSystemRights TakeOver =
        FileSystemRights.ChangePermissions | FileSystemRights.TakeOwnership | GenericAll | GenericWrite;

    private const FileSystemRights FileRisk =
        TakeOver | FileSystemRights.WriteData | FileSystemRights.AppendData | FileSystemRights.Delete;

    private const FileSystemRights FolderRisk =
        TakeOver | FileSystemRights.CreateFiles | FileSystemRights.CreateDirectories |
        FileSystemRights.DeleteSubdirectoriesAndFiles | FileSystemRights.Delete;

    // For parent folders, only renaming/replacing the chain matters (C:\ lets users create folders; that's fine).
    private const FileSystemRights ParentRisk =
        TakeOver | FileSystemRights.DeleteSubdirectoriesAndFiles | FileSystemRights.Delete;

    private static readonly HashSet<SecurityIdentifier> Trusted =
    [
        new(WellKnownSidType.LocalSystemSid, null),
        new(WellKnownSidType.BuiltinAdministratorsSid, null),
        new("S-1-5-80-956008885-3418522649-1831038044-1853292631-2271478464"), // TrustedInstaller
    ];

    public static List<string> FindNonAdminWriteAccess(string exePath)
    {
        var issues = new List<string>();
        string fullPath = Path.GetFullPath(exePath);
        Check(issues, fullPath, () => new FileInfo(fullPath).GetAccessControl(), FileRisk);

        var folder = new DirectoryInfo(Path.GetDirectoryName(fullPath)!);
        Check(issues, folder.FullName, () => folder.GetAccessControl(), FolderRisk);

        for (var parent = folder.Parent; parent is not null; parent = parent.Parent)
        {
            var p = parent;
            Check(issues, p.FullName, () => p.GetAccessControl(), ParentRisk);
        }

        return issues.Distinct().ToList();
    }

    private static void Check(List<string> issues, string path, Func<FileSystemSecurity> getSecurity, FileSystemRights risky)
    {
        FileSystemSecurity security;
        try
        {
            security = getSecurity();
        }
        catch (Exception)
        {
            return;
        }

        if (security.GetOwner(typeof(SecurityIdentifier)) is SecurityIdentifier owner && !Trusted.Contains(owner))
            issues.Add($"{path} is owned by {Describe(owner)}");

        foreach (FileSystemAccessRule rule in security.GetAccessRules(true, true, typeof(SecurityIdentifier)))
        {
            if (rule.AccessControlType != AccessControlType.Allow ||
                rule.PropagationFlags.HasFlag(PropagationFlags.InheritOnly))
                continue;
            if (rule.IdentityReference is not SecurityIdentifier sid || Trusted.Contains(sid))
                continue;
            if ((rule.FileSystemRights & risky) != 0)
                issues.Add($"{Describe(sid)} can modify {path}");
        }
    }

    private static string Describe(SecurityIdentifier sid)
    {
        try
        {
            return sid.Translate(typeof(NTAccount)).Value;
        }
        catch (Exception)
        {
            return sid.Value;
        }
    }
}
