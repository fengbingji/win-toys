using System;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Interop;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace WinToys.UI
{
    public static class UiThemeHelper
    {
        private const int DWMWA_USE_IMMUTABLE_DARK_MODE_BEFORE_20H1 = 19;
        private const int DWMWA_USE_IMMUTABLE_DARK_MODE = 20;
        private const int DWMWA_BORDER_COLOR = 34;
        private const int DWMWA_CAPTION_COLOR = 35;
        private const int DWMWA_TEXT_COLOR = 36;

        [DllImport("dwmapi.dll")]
        private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int attrValue, int attrSize);

        public static void ApplyAppWindowIcon(Window window)
        {
            if (window == null) return;
            try
            {
                Assembly asm = Assembly.GetExecutingAssembly();
                string[] names = asm.GetManifestResourceNames();
                for (int i = 0; i < names.Length; i++)
                {
                    if (names[i].EndsWith("WinToys.ico", StringComparison.OrdinalIgnoreCase))
                    {
                        using (Stream stream = asm.GetManifestResourceStream(names[i]))
                        {
                            if (stream != null)
                            {
                                IconBitmapDecoder decoder = new IconBitmapDecoder(
                                    stream,
                                    BitmapCreateOptions.PreservePixelFormat,
                                    BitmapCacheOption.OnLoad);
                                if (decoder.Frames.Count > 0)
                                {
                                    // Pick 32x32 or largest available crisp frame
                                    ImageSource best = decoder.Frames[0];
                                    for (int f = 0; f < decoder.Frames.Count; f++)
                                    {
                                        if (decoder.Frames[f].PixelWidth == 32)
                                        {
                                            best = decoder.Frames[f];
                                            break;
                                        }
                                    }
                                    window.Icon = best;
                                }
                            }
                        }
                        break;
                    }
                }
            }
            catch
            {
            }
        }

        public static void ApplyDarkTitleBar(Window window)
        {
            if (window == null) return;
            window.SourceInitialized += delegate(object s, EventArgs e)
            {
                try
                {
                    IntPtr hwnd = new WindowInteropHelper(window).Handle;
                    if (hwnd == IntPtr.Zero) return;

                    int dark = 1;
                    DwmSetWindowAttribute(hwnd, DWMWA_USE_IMMUTABLE_DARK_MODE, ref dark, sizeof(int));
                    DwmSetWindowAttribute(hwnd, DWMWA_USE_IMMUTABLE_DARK_MODE_BEFORE_20H1, ref dark, sizeof(int));

                    // Win11: Match caption color to #1C1C22 (COLORREF = 0x00BBGGRR -> 0x00221C1C)
                    int captionColor = 0x00221C1C;
                    DwmSetWindowAttribute(hwnd, DWMWA_CAPTION_COLOR, ref captionColor, sizeof(int));

                    // #F3F4F6 -> 0x00F6F4F3
                    int textColor = 0x00F6F4F3;
                    DwmSetWindowAttribute(hwnd, DWMWA_TEXT_COLOR, ref textColor, sizeof(int));

                    // #383A46 -> 0x00463A38
                    int borderColor = 0x00463A38;
                    DwmSetWindowAttribute(hwnd, DWMWA_BORDER_COLOR, ref borderColor, sizeof(int));
                }
                catch
                {
                }
            };
        }

        public static void ApplyDarkScrollBarResource(FrameworkElement target)
        {
            if (target == null) return;
            target.Resources[typeof(ScrollBar)] = CreateSlimScrollBarStyle();
        }

        public static Style CreateSlimScrollBarStyle()
        {
            string xaml =
                "<Style xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' " +
                "       xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml' " +
                "       TargetType='ScrollBar'>" +
                "  <Setter Property='Stylus.IsPressAndHoldEnabled' Value='False'/>" +
                "  <Setter Property='Stylus.IsFlicksEnabled' Value='False'/>" +
                "  <Setter Property='Background' Value='Transparent'/>" +
                "  <Setter Property='Width' Value='7'/>" +
                "  <Setter Property='MinWidth' Value='7'/>" +
                "  <Setter Property='Template'>" +
                "    <Setter.Value>" +
                "      <ControlTemplate TargetType='ScrollBar'>" +
                "        <Grid x:Name='Bg' Background='Transparent' SnapsToDevicePixels='True' Margin='1,2,1,2'>" +
                "          <Track x:Name='PART_Track' IsDirectionReversed='True'>" +
                "            <Track.DecreaseRepeatButton>" +
                "              <RepeatButton Command='{x:Static ScrollBar.PageUpCommand}' Opacity='0' Focusable='False' IsTabStop='False'/>" +
                "            </Track.DecreaseRepeatButton>" +
                "            <Track.Thumb>" +
                "              <Thumb Focusable='False' IsTabStop='False'>" +
                "                <Thumb.Template>" +
                "                  <ControlTemplate TargetType='Thumb'>" +
                "                    <Border x:Name='ThumbBd' Background='#4B5164' Opacity='0.75' CornerRadius='2.5'/>" +
                "                    <ControlTemplate.Triggers>" +
                "                      <Trigger Property='IsMouseOver' Value='True'>" +
                "                        <Setter TargetName='ThumbBd' Property='Background' Value='#78829C'/>" +
                "                        <Setter TargetName='ThumbBd' Property='Opacity' Value='0.95'/>" +
                "                      </Trigger>" +
                "                      <Trigger Property='IsDragging' Value='True'>" +
                "                        <Setter TargetName='ThumbBd' Property='Background' Value='#94A3B8'/>" +
                "                        <Setter TargetName='ThumbBd' Property='Opacity' Value='1'/>" +
                "                      </Trigger>" +
                "                    </ControlTemplate.Triggers>" +
                "                  </ControlTemplate>" +
                "                </Thumb.Template>" +
                "              </Thumb>" +
                "            </Track.Thumb>" +
                "            <Track.IncreaseRepeatButton>" +
                "              <RepeatButton Command='{x:Static ScrollBar.PageDownCommand}' Opacity='0' Focusable='False' IsTabStop='False'/>" +
                "            </Track.IncreaseRepeatButton>" +
                "          </Track>" +
                "        </Grid>" +
                "      </ControlTemplate>" +
                "    </Setter.Value>" +
                "  </Setter>" +
                "  <Style.Triggers>" +
                "    <Trigger Property='Orientation' Value='Horizontal'>" +
                "      <Setter Property='Width' Value='Auto'/>" +
                "      <Setter Property='MinWidth' Value='0'/>" +
                "      <Setter Property='Height' Value='7'/>" +
                "      <Setter Property='MinHeight' Value='7'/>" +
                "      <Setter Property='Template'>" +
                "        <Setter.Value>" +
                "          <ControlTemplate TargetType='ScrollBar'>" +
                "            <Grid Background='Transparent' SnapsToDevicePixels='True' Margin='2,1,2,1'>" +
                "              <Track x:Name='PART_Track' IsDirectionReversed='False'>" +
                "                <Track.DecreaseRepeatButton>" +
                "                  <RepeatButton Command='{x:Static ScrollBar.PageLeftCommand}' Opacity='0' Focusable='False' IsTabStop='False'/>" +
                "                </Track.DecreaseRepeatButton>" +
                "                <Track.Thumb>" +
                "                  <Thumb Focusable='False' IsTabStop='False'>" +
                "                    <Thumb.Template>" +
                "                      <ControlTemplate TargetType='Thumb'>" +
                "                        <Border x:Name='ThumbBd' Background='#4B5164' Opacity='0.75' CornerRadius='2.5'/>" +
                "                        <ControlTemplate.Triggers>" +
                "                          <Trigger Property='IsMouseOver' Value='True'>" +
                "                            <Setter TargetName='ThumbBd' Property='Background' Value='#78829C'/>" +
                "                            <Setter TargetName='ThumbBd' Property='Opacity' Value='0.95'/>" +
                "                          </Trigger>" +
                "                          <Trigger Property='IsDragging' Value='True'>" +
                "                            <Setter TargetName='ThumbBd' Property='Background' Value='#94A3B8'/>" +
                "                            <Setter TargetName='ThumbBd' Property='Opacity' Value='1'/>" +
                "                          </Trigger>" +
                "                        </ControlTemplate.Triggers>" +
                "                      </ControlTemplate>" +
                "                    </Thumb.Template>" +
                "                  </Thumb>" +
                "                </Track.Thumb>" +
                "                <Track.IncreaseRepeatButton>" +
                "                  <RepeatButton Command='{x:Static ScrollBar.PageRightCommand}' Opacity='0' Focusable='False' IsTabStop='False'/>" +
                "                </Track.IncreaseRepeatButton>" +
                "              </Track>" +
                "            </Grid>" +
                "          </ControlTemplate>" +
                "        </Setter.Value>" +
                "      </Setter>" +
                "    </Trigger>" +
                "  </Style.Triggers>" +
                "</Style>";
            return (Style)XamlReader.Parse(xaml);
        }

        public static void ApplyDarkComboBoxTheme(ComboBox combo)
        {
            if (combo == null) return;
            combo.Style = CreateDarkComboBoxStyle();
            combo.ItemContainerStyle = CreateDarkComboBoxItemStyle();
        }

        private static Style CreateDarkComboBoxStyle()
        {
            string xaml =
                "<Style xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' " +
                "       xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml' " +
                "       TargetType='ComboBox'>" +
                "  <Setter Property='Foreground' Value='#F3F4F6'/>" +
                "  <Setter Property='Background' Value='#18181E'/>" +
                "  <Setter Property='BorderBrush' Value='#404452'/>" +
                "  <Setter Property='BorderThickness' Value='1'/>" +
                "  <Setter Property='VerticalContentAlignment' Value='Center'/>" +
                "  <Setter Property='HorizontalContentAlignment' Value='Left'/>" +
                "  <Setter Property='SnapsToDevicePixels' Value='True'/>" +
                "  <Setter Property='Template'>" +
                "    <Setter.Value>" +
                "      <ControlTemplate TargetType='ComboBox'>" +
                "        <Grid>" +
                "          <ToggleButton x:Name='ToggleButton' " +
                "                        Focusable='False' ClickMode='Press' " +
                "                        IsChecked='{Binding IsDropDownOpen, Mode=TwoWay, RelativeSource={RelativeSource TemplatedParent}}'>" +
                "            <ToggleButton.Template>" +
                "              <ControlTemplate TargetType='ToggleButton'>" +
                "                <Border x:Name='Bd' Background='#18181E' BorderBrush='#404452' BorderThickness='1' CornerRadius='4'>" +
                "                  <Grid>" +
                "                    <Grid.ColumnDefinitions>" +
                "                      <ColumnDefinition Width='*'/>" +
                "                      <ColumnDefinition Width='28'/>" +
                "                    </Grid.ColumnDefinitions>" +
                "                    <Path Grid.Column='1' HorizontalAlignment='Center' VerticalAlignment='Center' " +
                "                          Data='M 0,0 L 4,4 L 8,0' Stroke='#9CA3AF' StrokeThickness='1.6' " +
                "                          StrokeStartLineCap='Round' StrokeEndLineCap='Round' StrokeLineJoin='Round'/>" +
                "                  </Grid>" +
                "                </Border>" +
                "                <ControlTemplate.Triggers>" +
                "                  <Trigger Property='IsMouseOver' Value='True'>" +
                "                    <Setter TargetName='Bd' Property='BorderBrush' Value='#64748B'/>" +
                "                    <Setter TargetName='Bd' Property='Background' Value='#1E1F27'/>" +
                "                  </Trigger>" +
                "                  <Trigger Property='IsChecked' Value='True'>" +
                "                    <Setter TargetName='Bd' Property='BorderBrush' Value='#0078D4'/>" +
                "                  </Trigger>" +
                "                </ControlTemplate.Triggers>" +
                "              </ControlTemplate>" +
                "            </ToggleButton.Template>" +
                "          </ToggleButton>" +
                "          <ContentPresenter x:Name='ContentSite' IsHitTestVisible='False' " +
                "                            Content='{TemplateBinding SelectionBoxItem}' " +
                "                            ContentTemplate='{TemplateBinding SelectionBoxItemTemplate}' " +
                "                            ContentTemplateSelector='{TemplateBinding ItemTemplateSelector}' " +
                "                            Margin='10,0,28,0' " +
                "                            VerticalAlignment='Center' HorizontalAlignment='Left' " +
                "                            TextElement.Foreground='#F3F4F6'/>" +
                "          <Popup x:Name='Popup' Placement='Bottom' IsOpen='{TemplateBinding IsDropDownOpen}' " +
                "                 AllowsTransparency='True' Focusable='False' PopupAnimation='Slide'>" +
                "            <Grid x:Name='DropDown' SnapsToDevicePixels='True' " +
                "                  MinWidth='{TemplateBinding ActualWidth}' MaxHeight='{TemplateBinding MaxDropDownHeight}'>" +
                "              <Border x:Name='DropDownBorder' Background='#22232B' BorderBrush='#404452' BorderThickness='1' CornerRadius='6' Margin='0,3,0,0'>" +
                "                <ScrollViewer Margin='3' SnapsToDevicePixels='True'>" +
                "                  <StackPanel IsItemsHost='True' KeyboardNavigation.DirectionalNavigation='Contained'/>" +
                "                </ScrollViewer>" +
                "              </Border>" +
                "            </Grid>" +
                "          </Popup>" +
                "        </Grid>" +
                "      </ControlTemplate>" +
                "    </Setter.Value>" +
                "  </Setter>" +
                "</Style>";
            return (Style)XamlReader.Parse(xaml);
        }

        private static Style CreateDarkComboBoxItemStyle()
        {
            string xaml =
                "<Style xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' " +
                "       xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml' " +
                "       TargetType='ComboBoxItem'>" +
                "  <Setter Property='Foreground' Value='#E5E7EB'/>" +
                "  <Setter Property='Background' Value='Transparent'/>" +
                "  <Setter Property='Padding' Value='10,7'/>" +
                "  <Setter Property='VerticalContentAlignment' Value='Center'/>" +
                "  <Setter Property='SnapsToDevicePixels' Value='True'/>" +
                "  <Setter Property='Template'>" +
                "    <Setter.Value>" +
                "      <ControlTemplate TargetType='ComboBoxItem'>" +
                "        <Border x:Name='ItemBd' Background='{TemplateBinding Background}' CornerRadius='4' Padding='{TemplateBinding Padding}' Margin='0,1'>" +
                "          <ContentPresenter VerticalAlignment='Center' HorizontalAlignment='Left'/>" +
                "        </Border>" +
                "        <ControlTemplate.Triggers>" +
                "          <Trigger Property='IsHighlighted' Value='True'>" +
                "            <Setter TargetName='ItemBd' Property='Background' Value='#2F3240'/>" +
                "            <Setter Property='Foreground' Value='#FFFFFF'/>" +
                "          </Trigger>" +
                "          <Trigger Property='IsSelected' Value='True'>" +
                "            <Setter TargetName='ItemBd' Property='Background' Value='#0078D4'/>" +
                "            <Setter Property='Foreground' Value='#FFFFFF'/>" +
                "          </Trigger>" +
                "        </ControlTemplate.Triggers>" +
                "      </ControlTemplate>" +
                "    </Setter.Value>" +
                "  </Setter>" +
                "</Style>";
            return (Style)XamlReader.Parse(xaml);
        }
    }
}
