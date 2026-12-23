// SPDX-License-Identifier: AGPL-3.0-only
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;
using static Endfield.CardGame.UiText;

namespace Endfield.CardGame;

public partial class AboutPanel : UserControl
{
    private const string Repository = "https://github.com/Dr-hydra/Endfield-Card-Game-Tool";
    private const string Group = "851586605";
    internal static string VersionText => "v" + typeof(App).Assembly.GetName().Version!.ToString(3);

    public AboutPanel()
    {
        InitializeComponent();
        VersionLabel.Text = VersionText;
        Address.Text = Repository;
        GroupNumber.Text = Group;
    }

    private void Open(string link)
    {
        if (!Uri.TryCreate(link,UriKind.Absolute,out var address) || address.Scheme != Uri.UriSchemeHttps ||
            address.Host is not ("github.com" or "space.bilibili.com" or "www.xiaoheihe.cn" or
                "discord.gg" or "afdian.com" or "paypal.me" or "ko-fi.com")) return;
        try { Process.Start(new ProcessStartInfo(address.AbsoluteUri) { UseShellExecute = true }); }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException)
        {
            MessageBox.Show(Window.GetWindow(this),Tr("无法打开默认浏览器。请复制以下链接。\n", "Could not open the browser. Copy this link instead.\n") + link,Tr("打开链接", "Open link"));
        }
    }

    private void OpenLink(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: string link }) Open(link);
    }
    private void OpenProject(object sender, RoutedEventArgs e) => Open(Repository);
    private void OpenIssues(object sender, RoutedEventArgs e) => Open(Repository + "/issues");
    private void OpenLicense(object sender, RoutedEventArgs e) => Open(Repository + "/blob/main/LICENSE");
    private void CopyProject(object sender, RoutedEventArgs e) => Copy(Repository,Tr("项目地址已复制", "Project link copied"));
    private void CopyGroup(object sender, RoutedEventArgs e) => Copy(Group,Tr("已复制 QQ 群号 ", "Copied QQ group ID ") + Group);

    private void Copy(string value,string success)
    {
        try { Clipboard.SetText(value); Feedback.Text = success; }
        catch (ExternalException) { Feedback.Text = Tr("剪贴板忙，请稍后重试。", "Clipboard busy. Try again."); }
    }

    private void SaveCode(object sender, RoutedEventArgs e)
    {
        var picker = new SaveFileDialog { FileName="wechat-appreciation", DefaultExt=".png", Filter=Tr("PNG 图片|*.png", "PNG image|*.png") };
        if (picker.ShowDialog(Window.GetWindow(this)) != true) return;
        try
        {
            using var input = Application.GetResourceStream(new Uri("/Endfield.CardGame;component/wechat-appreciation.png",UriKind.Relative))!.Stream;
            using var output = picker.OpenFile();
            input.CopyTo(output);
            Feedback.Text = Tr("微信赞赏码已保存", "WeChat QR code saved");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        { Feedback.Text = Tr("未能保存赞赏码，请检查目标目录。", "Could not save the QR code. Check the destination folder."); }
    }
}
