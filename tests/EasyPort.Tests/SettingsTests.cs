using System;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace EasyPort;

sealed partial class Controller
{
    async Task CheckDropdown(ComboBox field)
    {
        var scroll = settings.Viewer;
        var height = field.ActualHeight;
        var offset = scroll.VerticalOffset;
        var extent = scroll.ExtentHeight;
        foreach (bool open in new[] { true, false })
        {
            field.IsDropDownOpen = open;
            await Task.Delay(220);
            Check(field.IsDropDownOpen == open && Math.Abs(height - field.ActualHeight) < 0.1 &&
                Math.Abs(scroll.ExtentHeight - extent) < 0.1 && Math.Abs(scroll.VerticalOffset - offset) < 0.1,
                $"opening={open} keeps height and scroll offset stable");
        }
    }

    async Task CheckAppearance(string id)
    {
        settings.Show(null);
        await Task.Delay(300);
        settings.Groups.SelectedIndex = 4;
        settings.LanguageChoice.SelectedIndex = (int)InterfaceLanguage.English;
        await Task.Delay(350);
        await WaitSync();
        Check(L.Tag == "en-US" && settings.search.PlaceholderText == "Search settings" &&
            Preferences.Open().Language == InterfaceLanguage.English, "English UI applied and saved");
        await Snap(main, "english-settings");
        settings.Show(id);
        await Task.Delay(300);
        Check(screens.Single(s => s.Device.Id == id).Get(0x10).Name == "Brightness", "localized feature names");
        await Snap(main, "english-main");
        settings.Show(null);
        await Task.Delay(300);
        settings.Groups.SelectedIndex = 4;
        var index = settings.FontChoice.Items.IndexOf("Arial");
        Check(index > 0, "installed font is listed");
        settings.FontChoice.SelectedIndex = index;
        await Task.Delay(550);
        Check(Preferences.Open().FontName == "Arial" &&
            ((FontFamily)Resources["ContentControlThemeFontFamily"]).Source.StartsWith("Arial,"),
            "custom font applied and saved");
        settings.FontChoice.SelectedIndex = 0;
        await Task.Delay(500);
        Check(Preferences.Open().FontName == "", "font reset");
        settings.LanguageChoice.SelectedIndex = (int)InterfaceLanguage.Chinese;
        await Task.Delay(350);
        await WaitSync();
        Check(settings.search.PlaceholderText == "搜索设置", "Chinese UI restored");
    }

#if MOCK
    async Task CheckHotkeys(string id)
    {
        var fixedKey=new HotkeyBinding(id,Monitor.Hdmi1,3,'1');
        var cycle=new HotkeyBinding(id,null,3,'2');
        Check(prefs.Hotkeys.Count==0 && !hotkeys.IsRegistered(fixedKey),"no hotkeys by default");
        Check(AssignHotkey(null,fixedKey)=="" && AssignHotkey(null,cycle)=="" &&
            Preferences.Open().Hotkeys.SequenceEqual(new[]{fixedKey,cycle}),"hotkeys per port and cycle saved");
        Check(AssignHotkey(cycle,cycle with{Key='1'})!="" && hotkeys.IsRegistered(cycle),
            "conflict retains previous hotkey");
        int before=Monitor.Writes;
        HotkeyBinding captured=null;
        recording=(mods,key)=>captured=new HotkeyBinding(id,Monitor.Hdmi1,mods,key);
        HandleHotkey(fixedKey);
        recording=null;
        Check(captured==fixedKey && Monitor.Writes==before && !busy,"recording never invokes an existing binding");
        prefs.ConfirmInput=true;
        testDialog=null;
        var request=RunHotkey(fixedKey);
        for(int i=0;i<80 && testDialog?.IsLoaded!=true;i++) await Task.Delay(50);
        Check(asking && testDialog?.IsLoaded==true,"hotkey requests confirmation");
        testDialog.Hide();
        await request;
        Check(Monitor.Writes==before,"hotkey cancel does not switch");
        prefs.ConfirmInput=false;
        await RunHotkey(fixedKey);
        Check(Monitor.LastSource==Monitor.Hdmi1 && Monitor.Writes==before+1,"hotkey targets the assigned input");
        await RunHotkey(cycle);
        Check(Monitor.LastSource==Monitor.Hdmi2 && Monitor.Writes==before+2,"hotkey cycles to next input");
        prefs.ExcludedPorts[id]=[Monitor.Hdmi1];
        Render();
        await RunHotkey(fixedKey);
        Check(!hotkeys.IsRegistered(cycle) && !hotkeys.IsRegistered(fixedKey) && Monitor.Writes==before+2,
            "hidden target and single visible input release keys");
        prefs.ExcludedPorts.Remove(id);
        Render();
        Check(hotkeys.IsRegistered(cycle) && hotkeys.IsRegistered(fixedKey),"keys return with visible inputs");
        AssignHotkey(fixedKey,null);
        AssignHotkey(cycle,null);
        Check(Preferences.Open().Hotkeys.Count==0,"hotkey removal persists");
    }
#endif
}
