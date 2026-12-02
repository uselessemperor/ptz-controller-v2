using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using PTZ_Controller_v2.Models;
using PTZ_Controller_v2.Services.CameraControl;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Windows.Media.Core;
using Windows.Media.Playback;

namespace PTZ_Controller_v2;

public sealed partial class CameraControlWindow
{
    [Flags]
    private enum ImageGroups
    {
        WhiteBalance = 1,
        Exposure = 2,
        Picture = 4,
        All = WhiteBalance | Exposure | Picture
    }

    private readonly CancellationTokenSource _imageLifetime = new();
    private MediaPlayer? _targetPlayer;
    private bool _loadingMatch;
    private bool _updatingColor;
    private bool _imageClosed;

    private void LoadImageControls()
    {
        _updatingColor = true;
        SetWhiteBalanceComboBox(_settings.WhiteBalanceMode);
        SetExposureComboBox(_settings.ExposureMode);
        GainSlider.Value = _settings.Gain;
        RedGainBox.Value = _settings.RedGain ?? double.NaN;
        BlueGainBox.Value = _settings.BlueGain ?? double.NaN;
        RedGainSlider.Value = _settings.RedGain ?? 0;
        BlueGainSlider.Value = _settings.BlueGain ?? 0;
        BrightnessBox.Value = _settings.Brightness ?? double.NaN;
        SaturationBox.Value = _settings.Saturation ?? double.NaN;
        _updatingColor = false;
        ImageControls.IsEnabled = true;
        UpdateImageModes();
    }

    private void ImageMode_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_updatingColor && ImageControls != null)
            UpdateImageModes();
    }

    private void UpdateImageModes()
    {
        var whiteBalance = GetSelectedComboBoxText(WhiteBalanceModeComboBox);
        var exposure = GetSelectedComboBoxText(ExposureModeComboBox);
        ManualColorControls.Visibility = whiteBalance == nameof(WhiteBalanceMode.Manual)
            ? Visibility.Visible : Visibility.Collapsed;
        OnePushButton.Visibility = whiteBalance == nameof(WhiteBalanceMode.OnePush)
            ? Visibility.Visible : Visibility.Collapsed;
        GainSlider.IsEnabled = exposure == nameof(ExposureMode.Manual);
        BrightnessBox.IsEnabled = exposure == nameof(ExposureMode.Bright);
    }

    private void ColorSlider_ValueChanged(object sender, RangeBaseValueChangedEventArgs e)
    {
        var number = sender == RedGainSlider ? RedGainBox : BlueGainBox;
        if (_updatingColor || number == null)
            return;

        _updatingColor = true;
        number.Value = Math.Round(e.NewValue);
        _updatingColor = false;
    }

    private void ColorNumber_ValueChanged(NumberBox sender, NumberBoxValueChangedEventArgs args)
    {
        var slider = sender == RedGainBox ? RedGainSlider : BlueGainSlider;
        if (_updatingColor || slider == null || double.IsNaN(args.NewValue))
            return;

        _updatingColor = true;
        slider.Value = Math.Round(args.NewValue);
        _updatingColor = false;
    }

    private static int? ReadOptional(NumberBox box)
        => double.IsNaN(box.Value) ? null : (int)Math.Round(box.Value);

    private CameraSettings ReadImageControls()
    {
        return new CameraSettings
        {
            WhiteBalanceMode = Enum.Parse<WhiteBalanceMode>(GetSelectedComboBoxText(WhiteBalanceModeComboBox)),
            ExposureMode = Enum.Parse<ExposureMode>(GetSelectedComboBoxText(ExposureModeComboBox)),
            Gain = (int)Math.Round(GainSlider.Value),
            RedGain = ReadOptional(RedGainBox),
            BlueGain = ReadOptional(BlueGainBox),
            Brightness = ReadOptional(BrightnessBox),
            Saturation = ReadOptional(SaturationBox)
        };
    }

    private async void ApplyImage_Click(object sender, RoutedEventArgs e)
        => await ApplyCurrentImageAsync(measureWhiteBalance: false);

    private async void OnePush_Click(object sender, RoutedEventArgs e)
        => await ApplyCurrentImageAsync(measureWhiteBalance: true);

    private async Task ApplyCurrentImageAsync(bool measureWhiteBalance)
    {
        ImageControls.IsEnabled = false;
        ImageStatus.Text = "Sending image settings…";
        try
        {
            var source = ReadImageControls();
            var lifetime = _imageLifetime.Token;
            await _services.ImageSettingsGate.WaitAsync(lifetime);
            try
            {
                await ApplyCurrentCameraAsync(source, measureWhiteBalance, lifetime);
            }
            finally
            {
                _services.ImageSettingsGate.Release();
            }

            if (!_imageClosed)
                ImageStatus.Text = "Camera confirmed the commands. Check the preview for the result.";
        }
        catch (Exception ex)
        {
            if (!_imageClosed)
                ImageStatus.Text = $"Settings may be partially updated. {ex.Message}";
        }
        finally
        {
            if (!_imageClosed)
                ImageControls.IsEnabled = true;
        }
    }

    private async Task ApplyCurrentCameraAsync(CameraSettings source, bool measureWhiteBalance, CancellationToken lifetime)
    {
        using var timeout = CreateImageTimeout(lifetime);
        await using var protocol = _services.CameraControlProtocolFactory.Create(_camera);
        var destination = await _services.CameraRepository.GetSettingsForCameraAsync(_camera.Id);
        try
        {
            var groups = measureWhiteBalance ? ImageGroups.WhiteBalance : ImageGroups.All;
            await SendImageSettingsAsync(protocol, source, destination, groups, false, timeout.Token);
            if (measureWhiteBalance)
                await protocol.TriggerOnePushWhiteBalanceAsync(timeout.Token);
        }
        finally
        {
            await _services.CameraRepository.SaveImageSettingsAsync(destination);
        }
    }

    private static async Task SendImageSettingsAsync(ICameraControlProtocol protocol, CameraSettings source,
        CameraSettings destination, ImageGroups groups, bool applyTrims, CancellationToken token)
    {
        if (groups.HasFlag(ImageGroups.WhiteBalance))
        {
            await protocol.SetWhiteBalanceModeAsync(source.WhiteBalanceMode, token);
            destination.WhiteBalanceMode = source.WhiteBalanceMode;
            destination.AutoWhiteBalanceEnabled = source.WhiteBalanceMode == WhiteBalanceMode.Auto;
            if (source.WhiteBalanceMode == WhiteBalanceMode.Manual)
            {
                if (source.RedGain is int red)
                {
                    var level = Math.Clamp(red + (applyTrims ? destination.RedGainTrim : 0), 0, 255);
                    await protocol.SetRedGainAsync((byte)level, token);
                    destination.RedGain = level;
                }

                if (source.BlueGain is int blue)
                {
                    var level = Math.Clamp(blue + (applyTrims ? destination.BlueGainTrim : 0), 0, 255);
                    await protocol.SetBlueGainAsync((byte)level, token);
                    destination.BlueGain = level;
                }
            }
        }

        if (groups.HasFlag(ImageGroups.Exposure))
        {
            await protocol.SetExposureModeAsync(source.ExposureMode, token);
            destination.ExposureMode = source.ExposureMode;
            if (source.ExposureMode == ExposureMode.Manual)
            {
                await protocol.SetGainAsync((byte)source.Gain, token);
                destination.Gain = source.Gain;
            }
        }

        if (groups.HasFlag(ImageGroups.Picture))
        {
            if (destination.ExposureMode == ExposureMode.Bright && source.Brightness is int brightness)
            {
                await protocol.SetBrightnessAsync((byte)brightness, token);
                destination.Brightness = brightness;
            }

            if (source.Saturation is int saturation)
            {
                await protocol.SetSaturationAsync((byte)saturation, token);
                destination.Saturation = saturation;
            }
        }
    }

    private async void CameraTab_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (sender is not TabView tabs || MatchTab == null || TargetPreviewPanel == null || _services == null)
            return;

        if (tabs.SelectedItem != MatchTab)
        {
            StopTargetPreview();
            return;
        }

        if (_loadingMatch)
            return;

        _loadingMatch = true;
        MatchControls.IsEnabled = false;
        try
        {
            ReferenceLabel.Text = $"Reference camera · {_camera.CameraName}";
            var cameras = (await _services.CameraRepository.GetCamerasAsync())
                .Where(camera => camera.Id != _camera.Id).ToList();
            if (_imageClosed || tabs.SelectedItem != MatchTab)
                return;

            var checkedIds = TargetList.Children.OfType<CheckBox>()
                .Where(box => box.IsChecked == true).Select(box => ((Camera)box.Tag).Id).ToHashSet();
            var previewId = (TargetPicker.SelectedItem as Camera)?.Id;
            TargetList.Children.Clear();
            foreach (var camera in cameras)
                TargetList.Children.Add(new CheckBox
                {
                    Content = camera.CameraName,
                    Tag = camera,
                    IsChecked = checkedIds.Contains(camera.Id)
                });

            TargetPicker.ItemsSource = cameras;
            TargetPicker.SelectedItem = cameras.FirstOrDefault(camera => camera.Id == previewId) ?? cameras.FirstOrDefault();
            await LoadPresetsAsync((PresetPicker.SelectedItem as ImagePreset)?.Name);
            MatchStatus.Text = cameras.Count == 0 ? "Add another camera to match settings." : string.Empty;
        }
        catch (Exception ex)
        {
            if (!_imageClosed)
                MatchStatus.Text = $"Could not load cameras and presets. {ex.Message}";
        }
        finally
        {
            _loadingMatch = false;
            if (!_imageClosed)
                MatchControls.IsEnabled = true;
        }
    }

    private async Task LoadPresetsAsync(string? selectedName)
    {
        var presets = await _services.CameraRepository.GetImagePresetsAsync();
        if (_imageClosed)
            return;

        presets.Insert(0, new ImagePreset { Name = "Reference camera’s saved settings" });
        PresetPicker.ItemsSource = presets;
        PresetPicker.SelectedItem = presets.Find(preset => preset.Name == selectedName) ?? presets[0];
    }

    private async void TargetPicker_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (TrimControls == null || TargetPicker == null)
            return;

        StopTargetPreview();
        TrimControls.IsEnabled = false;
        if (TargetPicker.SelectedItem is not Camera target)
            return;

        TargetPreviewColumn.Width = new GridLength(1, GridUnitType.Star);
        TargetPreviewPanel.Visibility = Visibility.Visible;
        ReferencePreviewLabel.Visibility = Visibility.Visible;
        ReferencePreviewLabel.Text = $"Reference · {_camera.CameraName}    |    Target · {target.CameraName}";
        TargetPreviewMessage.Text = string.Empty;
        try
        {
            if (string.IsNullOrWhiteSpace(target.PreviewStreamUrl))
                TargetPreviewMessage.Text = "No preview stream configured for this camera.";
            else
            {
                _targetPlayer = new MediaPlayer { IsMuted = true };
                TargetPreviewPlayer.SetMediaPlayer(_targetPlayer);
                _targetPlayer.Source = MediaSource.CreateFromUri(new Uri(target.PreviewStreamUrl));
                _targetPlayer.Play();
            }
        }
        catch (Exception ex)
        {
            TargetPreviewMessage.Text = $"Preview unavailable. {ex.Message}";
        }

        try
        {
            var settings = await _services.CameraRepository.GetSettingsForCameraAsync(target.Id);
            if (!_imageClosed && ReferenceEquals(TargetPicker.SelectedItem, target))
            {
                RedTrimBox.Value = settings.RedGainTrim;
                BlueTrimBox.Value = settings.BlueGainTrim;
                TrimControls.IsEnabled = true;
            }
        }
        catch (Exception ex)
        {
            if (!_imageClosed && ReferenceEquals(TargetPicker.SelectedItem, target))
                MatchStatus.Text = $"Could not load target trims. {ex.Message}";
        }
    }

    private async void SaveTrims_Click(object sender, RoutedEventArgs e)
    {
        if (TargetPicker.SelectedItem is not Camera target)
            return;

        MatchControls.IsEnabled = false;
        try
        {
            await _services.CameraRepository.SaveWhiteBalanceTrimsAsync(target.Id,
                ReadOptional(RedTrimBox) ?? 0, ReadOptional(BlueTrimBox) ?? 0);
            MatchStatus.Text = $"Saved trims for {target.CameraName}. Apply manual white balance to use them.";
        }
        catch (Exception ex)
        {
            MatchStatus.Text = $"Could not save trims. {ex.Message}";
        }
        finally
        {
            MatchControls.IsEnabled = true;
        }
    }

    private async void SavePreset_Click(object sender, RoutedEventArgs e)
    {
        var name = PresetName.Text.Trim();
        if (name.Length == 0 || name == "Reference camera’s saved settings")
        {
            MatchStatus.Text = "Enter a different preset name.";
            return;
        }

        MatchControls.IsEnabled = false;
        try
        {
            var source = await _services.CameraRepository.GetSettingsForCameraAsync(_camera.Id);
            await _services.CameraRepository.SaveImagePresetAsync(new ImagePreset
            {
                Name = name,
                SettingsJson = JsonSerializer.Serialize(source, ImagePresetJsonContext.Default.CameraSettings)
            });
            await LoadPresetsAsync(name);
            MatchStatus.Text = $"Saved preset “{name}”.";
        }
        catch (Exception ex)
        {
            MatchStatus.Text = $"Could not save preset. {ex.Message}";
        }
        finally
        {
            MatchControls.IsEnabled = true;
        }
    }

    private async void MatchImage_Click(object sender, RoutedEventArgs e)
    {
        var targets = TargetList.Children.OfType<CheckBox>()
            .Where(box => box.IsChecked == true).Select(box => (Camera)box.Tag).ToList();
        var groups = (CopyWhiteBalance.IsChecked == true ? ImageGroups.WhiteBalance : 0)
            | (CopyExposure.IsChecked == true ? ImageGroups.Exposure : 0)
            | (CopyPicture.IsChecked == true ? ImageGroups.Picture : 0);
        if (targets.Count == 0 || groups == 0)
        {
            MatchStatus.Text = "Select at least one camera and one settings group.";
            return;
        }

        MatchControls.IsEnabled = false;
        try
        {
            var preset = PresetPicker.SelectedItem as ImagePreset;
            var source = string.IsNullOrEmpty(preset?.SettingsJson)
                ? await _services.CameraRepository.GetSettingsForCameraAsync(_camera.Id)
                : JsonSerializer.Deserialize(preset.SettingsJson, ImagePresetJsonContext.Default.CameraSettings)
                    ?? throw new InvalidOperationException("This preset has no settings.");
            var results = new List<string>();
            foreach (var target in targets)
            {
                if (_imageClosed)
                    break;

                MatchStatus.Text = string.Join(Environment.NewLine, results.Append($"Sending to {target.CameraName}…"));
                try
                {
                    var lifetime = _imageLifetime.Token;
                    await _services.ImageSettingsGate.WaitAsync(lifetime);
                    try
                    {
                        results.Add(await MatchTargetAsync(target, source, groups, lifetime));
                    }
                    finally
                    {
                        _services.ImageSettingsGate.Release();
                    }
                }
                catch (Exception ex)
                {
                    results.Add($"{target.CameraName} · Could not finish. {ex.Message}");
                }
            }

            if (!_imageClosed)
                MatchStatus.Text = string.Join(Environment.NewLine, results.Append("Check the previews to confirm the match."));
        }
        catch (Exception ex)
        {
            if (!_imageClosed)
                MatchStatus.Text = $"Could not load source settings. {ex.Message}";
        }
        finally
        {
            if (!_imageClosed)
                MatchControls.IsEnabled = true;
        }
    }

    private async Task<string> MatchTargetAsync(Camera target, CameraSettings source, ImageGroups groups,
        CancellationToken lifetime)
    {
        using var timeout = CreateImageTimeout(lifetime);
        await using var protocol = _services.CameraControlProtocolFactory.Create(target);
        var destination = await _services.CameraRepository.GetSettingsForCameraAsync(target.Id);
        var exposure = groups.HasFlag(ImageGroups.Exposure) ? source.ExposureMode : destination.ExposureMode;
        var brightnessSkipped = groups.HasFlag(ImageGroups.Picture) && source.Brightness.HasValue
            && exposure != ExposureMode.Bright;
        if (groups == ImageGroups.Picture && !source.Saturation.HasValue
            && (!source.Brightness.HasValue || brightnessSkipped))
        {
            return brightnessSkipped
                ? $"{target.CameraName} · Brightness requires Bright exposure."
                : $"{target.CameraName} · Source has no saved picture adjustments.";
        }

        try
        {
            await SendImageSettingsAsync(protocol, source, destination, groups, true, timeout.Token);
        }
        finally
        {
            await _services.CameraRepository.SaveImageSettingsAsync(destination);
        }

        return brightnessSkipped
            ? $"{target.CameraName} · Confirmed. Brightness requires Bright exposure."
            : $"{target.CameraName} · Commands confirmed";
    }

    private static CancellationTokenSource CreateImageTimeout(CancellationToken lifetime)
    {
        var timeout = CancellationTokenSource.CreateLinkedTokenSource(lifetime);
        timeout.CancelAfter(TimeSpan.FromSeconds(8));
        return timeout;
    }

    private void StopTargetPreview()
    {
        if (_targetPlayer != null)
        {
            TargetPreviewPlayer.SetMediaPlayer(null);
            _targetPlayer.Dispose();
            _targetPlayer = null;
        }
        TargetPreviewPanel.Visibility = Visibility.Collapsed;
        TargetPreviewColumn.Width = new GridLength(0);
        ReferencePreviewLabel.Visibility = Visibility.Collapsed;
    }

    private void CloseImageSettings()
    {
        _imageClosed = true;
        _imageLifetime.Cancel();
        _imageLifetime.Dispose();
        StopTargetPreview();
    }
}
