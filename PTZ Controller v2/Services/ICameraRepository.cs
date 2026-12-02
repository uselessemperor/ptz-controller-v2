using PTZ_Controller_v2.Models;
using System;
using System.Collections.Generic;
using System.Threading.Tasks;

namespace PTZ_Controller_v2.Services;

public interface ICameraRepository : IAsyncDisposable
{
    Task InitializeAsync();

    Task<List<Camera>> GetCamerasAsync();

    Task<Camera?> GetCameraAsync(int cameraId);

    Task<int> SaveCameraAsync(Camera camera);

    Task<int> DeleteCameraAsync(Camera camera);

    Task<CameraSettings> GetSettingsForCameraAsync(int cameraId);

    Task SaveImageSettingsAsync(CameraSettings settings);

    Task SaveCameraSpeedAsync(int cameraId, bool pan, int speed);

    Task SaveWhiteBalanceTrimsAsync(int cameraId, int red, int blue);

    Task<List<ImagePreset>> GetImagePresetsAsync();

    Task SaveImagePresetAsync(ImagePreset preset);

    Task<int> DeleteCameraSettingsAsync(int cameraId);
}