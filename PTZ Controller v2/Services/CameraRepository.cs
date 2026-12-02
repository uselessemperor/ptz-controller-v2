using PTZ_Controller_v2.Models;
using SQLite;
using System.Collections.Generic;
using System.Threading.Tasks;

namespace PTZ_Controller_v2.Services;

public sealed class CameraRepository : ICameraRepository
{
    private readonly SQLiteAsyncConnection _database;
    private bool _initialized;

    public CameraRepository(string dbPath)
    {
        _database = new SQLiteAsyncConnection(dbPath);
    }

    public async Task InitializeAsync()
    {
        if (_initialized)
            return;

        await _database.CreateTableAsync<Camera>();
        await _database.CreateTableAsync<CameraSettings>();

        await _database.CreateTableAsync<ImagePreset>();

        _initialized = true;
    }

    public async Task<List<Camera>> GetCamerasAsync()
    {
        await InitializeAsync();
        return await _database.Table<Camera>().ToListAsync();
    }

    public async Task<Camera?> GetCameraAsync(int cameraId)
    {
        await InitializeAsync();

        return await _database
            .Table<Camera>()
            .Where(c => c.Id == cameraId)
            .FirstOrDefaultAsync();
    }

    public async Task<int> SaveCameraAsync(Camera camera)
    {
        await InitializeAsync();

        if (camera.Id == 0)
        {
            await _database.InsertAsync(camera);

            var defaultSettings = new CameraSettings
            {
                CameraId = camera.Id,
                ExposureMode = ExposureMode.FullAuto,
                WhiteBalanceMode = WhiteBalanceMode.Auto,
                AutoWhiteBalanceEnabled = true,
                Gain = 0,
                CurrentZoom = 0,
                PanSpeed = 10,
                TiltSpeed = 10
            };

            await _database.InsertAsync(defaultSettings);

            return camera.Id;
        }

        return await _database.UpdateAsync(camera);
    }

    public async Task<int> DeleteCameraAsync(Camera camera)
    {
        await InitializeAsync();

        await DeleteCameraSettingsAsync(camera.Id);

        return await _database.DeleteAsync(camera);
    }

    public async Task<CameraSettings> GetSettingsForCameraAsync(int cameraId)
    {
        await InitializeAsync();

        var settings = await _database
            .Table<CameraSettings>()
            .Where(s => s.CameraId == cameraId)
            .FirstOrDefaultAsync();

        if (settings != null)
            return settings;

        settings = new CameraSettings
        {
            CameraId = cameraId,
            ExposureMode = ExposureMode.FullAuto,
            WhiteBalanceMode = WhiteBalanceMode.Auto,
            AutoWhiteBalanceEnabled = true,
            Gain = 0,
            CurrentZoom = 0,
            PanSpeed = 10,
            TiltSpeed = 10
        };

        await _database.InsertAsync(settings);

        return settings;
    }

    public async Task SaveImageSettingsAsync(CameraSettings settings)
    {
        await InitializeAsync();
        await _database.ExecuteAsync(
            """
            UPDATE CameraSettings SET ExposureMode = ?, WhiteBalanceMode = ?, AutoWhiteBalanceEnabled = ?,
                Gain = ?, RedGain = ?, BlueGain = ?, Brightness = ?, Saturation = ?
            WHERE Id = ?
            """,
            settings.ExposureMode, settings.WhiteBalanceMode, settings.AutoWhiteBalanceEnabled,
            settings.Gain, settings.RedGain, settings.BlueGain, settings.Brightness, settings.Saturation, settings.Id);
    }

    public async Task SaveCameraSpeedAsync(int cameraId, bool pan, int speed)
    {
        await InitializeAsync();
        var statement = pan
            ? "UPDATE CameraSettings SET PanSpeed = ? WHERE CameraId = ?"
            : "UPDATE CameraSettings SET TiltSpeed = ? WHERE CameraId = ?";
        await _database.ExecuteAsync(statement, speed, cameraId);
    }

    public async Task SaveWhiteBalanceTrimsAsync(int cameraId, int red, int blue)
    {
        await InitializeAsync();
        await _database.ExecuteAsync(
            "UPDATE CameraSettings SET RedGainTrim = ?, BlueGainTrim = ? WHERE CameraId = ?", red, blue, cameraId);
    }

    public async Task<int> DeleteCameraSettingsAsync(int cameraId)
    {
        await InitializeAsync();

        var settings = await _database
            .Table<CameraSettings>()
            .Where(s => s.CameraId == cameraId)
            .ToListAsync();

        var deleteCount = 0;

        foreach (var item in settings)
        {
            deleteCount += await _database.DeleteAsync(item);
        }

        return deleteCount;
    }

    public async Task<List<ImagePreset>> GetImagePresetsAsync()
    {
        await InitializeAsync();
        return await _database.Table<ImagePreset>().OrderBy(preset => preset.Name).ToListAsync();
    }

    public async Task SaveImagePresetAsync(ImagePreset preset)
    {
        await InitializeAsync();
        await _database.InsertOrReplaceAsync(preset);
    }

    public async ValueTask DisposeAsync()
    {
        await _database.CloseAsync();
    }
}