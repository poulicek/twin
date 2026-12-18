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

    [TestMethod] public void Equal_accounts_have_equal_hashes()
    {
        Assert.AreEqual(OnlineServices.AccountOf(@"gdrive:\*B@example.com")!.Value.GetHashCode(), OnlineServices.AccountOf(@"gdrive:\*b@example.com")!.Value.GetHashCode());
    }
}
