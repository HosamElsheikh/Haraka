namespace Haraka.Tests;

/// <summary>The sync folder as typed or pasted: paths, and the web address of a folder in your own OneDrive.</summary>
public sealed class FolderLinkTests
{
    static readonly (string, string)[] Mine = { ("https://firm-my.sharepoint.com/personal/me_firm_com/Documents/", @"C:\Users\me\OneDrive - Firm") };

    [Theory]
    [InlineData(@"C:\Users\me\Dropbox", @"C:\Users\me\Dropbox\Haraka")]
    [InlineData(@"  ""C:\Users\me\Dropbox\Haraka\""  ", @"C:\Users\me\Dropbox\Haraka")]   // "Copy as path" adds quotes
    [InlineData(@"\\nas\home\sync", @"\\nas\home\sync\Haraka")]
    [InlineData("file:///C:/Users/me/My%20Drive", @"C:\Users\me\My Drive\Haraka")]
    [InlineData(@"E:\", @"E:\Haraka")]
    [InlineData("https://firm-my.sharepoint.com/personal/me_firm_com/Documents/Apps/Haraka", @"C:\Users\me\OneDrive - Firm\Apps\Haraka")]
    [InlineData("https://firm-my.sharepoint.com/personal/me_firm_com/Documents", @"C:\Users\me\OneDrive - Firm\Haraka")]
    [InlineData("https://firm-my.sharepoint.com/:f:/r/personal/me_firm_com/Documents/My%20Apps?csf=1&web=1", @"C:\Users\me\OneDrive - Firm\My Apps\Haraka")]
    [InlineData("https://firm-my.sharepoint.com/personal/me_firm_com/_layouts/15/onedrive.aspx?id=%2Fpersonal%2Fme%5Ffirm%5Fcom%2FDocuments%2FHaraka&view=0", @"C:\Users\me\OneDrive - Firm\Haraka")]
    public void Paths_and_your_own_OneDrive_links_become_a_folder(string typed, string folder)
    {
        Assert.Equal(folder, FolderLink.Resolve(typed, Mine, out var problem));
        Assert.Equal("", problem);
    }

    [Theory]
    [InlineData("")]
    [InlineData("OneDrive")]
    [InlineData(@"C:relative")]
    [InlineData("https://1drv.ms/f/s!abc")]
    [InlineData("https://firm-my.sharepoint.com/:f:/g/personal/me_firm_com/EabcDEF?e=xyz")]                        // a sharing code
    [InlineData("https://firm-my.sharepoint.com/personal/other_firm_com/Documents/Haraka")]                        // someone else's
    [InlineData("https://evil.example/personal/me_firm_com/Documents/Haraka")]
    [InlineData("https://firm-my.sharepoint.com/x?id=%2Fpersonal%2Fme_firm_com%2FDocuments%2F..%2F..%2FWindows")]  // never outside OneDrive
    public void Anything_else_says_why_and_changes_nothing(string typed)
    {
        Assert.Null(FolderLink.Resolve(typed, Mine, out var problem));
        Assert.NotEqual("", problem);
    }
}
