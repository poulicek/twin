namespace Twin.Tests;

// Which service and account a path belongs to: no network, no sign-in.
[TestClass]
public class OnlineServicesTests
{
    [TestMethod] public void A_path_belongs_to_its_service_and_nothing_else_is_online()
    {
        Assert.AreEqual(OnlinePath.Title, OnlineServices.For(@"onedrive:\a")!.Name); Assert.AreEqual(OnlinePath.GoogleTitle, OnlineServices.For(@"gdrive:\a")!.Name);
        Assert.IsNull(OnlineServices.For(@"C:\a")); Assert.IsNull(OnlineServices.AccountOf(@"C:\a")); Assert.IsNull(OnlineServices.AccountOf(""));
    }

    [TestMethod] public void The_first_account_of_two_services_is_not_one_account()
    {
        Assert.AreNotEqual(OnlineServices.AccountOf(@"onedrive:\x"), OnlineServices.AccountOf(@"gdrive:\x"));
        Assert.AreEqual(OnlineServices.AccountOf(@"gdrive:\x\y"), OnlineServices.AccountOf(@"gdrive:\z"));
        Assert.AreEqual(OnlineServices.AccountOf(@"onedrive:\x"), OnlineServices.AccountOf(@"onedrive:\z\y"));
    }

    [TestMethod] public void Further_accounts_are_told_apart_by_name_without_regard_to_case()
    {
        foreach (var scheme in new[] { @"onedrive:\", @"gdrive:\" })
        {
            Assert.AreEqual(OnlineServices.AccountOf(scheme + @"*B@example.com\x"), OnlineServices.AccountOf(scheme + @"*b@example.com\y\z"));
            Assert.AreNotEqual(OnlineServices.AccountOf(scheme + @"*b@example.com"), OnlineServices.AccountOf(scheme + @"*c@example.com"));
            Assert.AreNotEqual(OnlineServices.AccountOf(scheme + @"*b@example.com"), OnlineServices.AccountOf(scheme + @"x"));
            Assert.AreEqual(scheme + "*b@example.com", OnlineServices.AccountOf(scheme + @"*b@example.com\x")!.Value.Root);
        }
        Assert.AreEqual(@"gdrive:\", OnlineServices.AccountOf(@"gdrive:\x")!.Value.Root); Assert.AreEqual(@"onedrive:\", OnlineServices.AccountOf(@"onedrive:\x")!.Value.Root);
    }

    [TestMethod] public void The_scheme_is_matched_without_regard_to_case_and_a_local_path_has_no_service()
    {
        Assert.AreSame(OnlineServices.For(@"onedrive:\a"), OnlineServices.For(@"ONEDRIVE:\b")); Assert.AreSame(OnlineServices.For(@"gdrive:\a"), OnlineServices.Of(@"GDrive:\"));
        Assert.AreNotSame(OnlineServices.For(@"onedrive:\a"), OnlineServices.For(@"gdrive:\a"));
        Assert.IsNull(OnlineServices.For(@"C:\gdrive:")); Assert.ThrowsExactly<InvalidOperationException>(() => OnlineServices.Of(@"C:\x"));
        Assert.AreEqual(@"C:\x", OnlineServices.MigrateOld(@"C:\x")); Assert.AreEqual(@"gdrive:\OneDrive\x", OnlineServices.MigrateOld(@"gdrive:\OneDrive\x"));
    }

    [TestMethod] public void A_typed_link_belongs_to_the_service_that_owns_it()
    {
        Assert.AreSame(OnlineServices.All[0], OnlineServices.ForLink("https://1drv.ms/f/s!Abc")); Assert.AreSame(OnlineServices.All[1], OnlineServices.ForLink("https://drive.google.com/drive/folders/1AbCdEfGhIjKlM"));
        Assert.IsNull(OnlineServices.ForLink("https://evil.example/1drv.ms")); Assert.IsNull(OnlineServices.ForLink(@"C:\x"));
    }

    [TestMethod] public void Each_service_says_what_delete_means_and_what_its_root_is_called()
    {
        Assert.AreEqual("recycle bin", OnlineServices.Of(@"onedrive:\").DeleteGoesTo); Assert.AreEqual("trash", OnlineServices.Of(@"gdrive:\").DeleteGoesTo);
        Assert.AreEqual(OnlinePath.GoogleTitle, OnlineServices.Of(@"gdrive:\").Name); Assert.IsFalse(OnlineServices.All.Any(s => s.Waiting)); Assert.IsFalse(OnlineServices.All.Any(s => s.CancelSignIn()));
        Assert.AreEqual(OnlinePath.GoogleTitle, PaneLocation.TitleOf(@"gdrive:\")); Assert.AreEqual(OnlinePath.Title, PaneLocation.TitleOf(@"onedrive:\"));
    }

    [TestMethod] public void Office_opens_nothing_of_Drive_and_only_its_own_documents_of_OneDrive()
    {
        Assert.IsNull(OnlineServices.Of(@"gdrive:\").OfficeAddress(@"gdrive:\a.docx", "docx"));
        Assert.IsNull(OnlineServices.Of(@"onedrive:\").OfficeAddress(@"onedrive:\a.txt", "txt"));
    }

    [TestMethod] public void Equal_accounts_have_equal_hashes()
    {
        Assert.AreEqual(OnlineServices.AccountOf(@"gdrive:\*B@example.com")!.Value.GetHashCode(), OnlineServices.AccountOf(@"gdrive:\*b@example.com")!.Value.GetHashCode());
    }
}
