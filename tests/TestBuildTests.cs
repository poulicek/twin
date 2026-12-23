using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Twin.Tests;

[TestClass]
public class TestBuildTests
{
    [TestMethod]
    public void The_title_starts_with_the_name_of_a_test_build()
    {
        Assert.AreEqual("[find-replace] Music - Twin", TestBuild.Title("Music", "find-replace"));
        Assert.AreEqual("[find-replace] Twin", TestBuild.Title("", "find-replace"));
    }

    [TestMethod]
    public void An_ordinary_build_has_the_plain_title()
    {
        Assert.AreEqual("Music - Twin", TestBuild.Title("Music", null));
        Assert.AreEqual("Twin", TestBuild.Title("", ""));
        Assert.IsNull(TestBuild.Name);
    }
}
