using FanControl.Ipc;

namespace FanControl.Service;

internal static class IpcDispatcher
{
    public static IpcResponse Handle(FanControlHost host, IpcRequest request)
    {
        try
        {
            switch (request.Command)
            {
                case Commands.Status:
                    return IpcResponse.Success(host.GetStatus(includeGpu: request.Gpu == true));
                case Commands.ListConfigs:
                    return new IpcResponse(true, Configs: host.ListConfigs().ToArray());
                case Commands.SetSpeed:
                    host.SetSpeed(request.Fan, request.Speed ?? throw new ArgumentException("set-speed needs 'speed'."));
                    break;
                case Commands.SetReadOnly:
                    host.SetReadOnly(request.Value ?? throw new ArgumentException("set-readonly needs 'value'."));
                    break;
                case Commands.SetConfig:
                    host.SelectConfig(request.ConfigId ?? throw new ArgumentException("set-config needs 'configId'."));
                    break;
                case Commands.Start:
                    host.Start();
                    break;
                case Commands.Stop:
                    host.Stop();
                    break;
                case Commands.GetCurves:
                    return new IpcResponse(true, Status: host.GetStatus(), Curves: host.GetCurves());
                case Commands.SaveCurves:
                    host.SaveCurves(request.Curves ?? throw new ArgumentException("save-curves needs 'curves'."));
                    return new IpcResponse(true, Status: host.GetStatus(), Curves: host.GetCurves());
                case Commands.GetConfig:
                    return new IpcResponse(true, Bundle: host.GetConfigBundle(request.ConfigId));
                case Commands.ResetCurves:
                    host.ResetCurves();
                    return new IpcResponse(true, Status: host.GetStatus(), Curves: host.GetCurves());
                default:
                    return IpcResponse.Failure($"Unknown command '{request.Command}'.");
            }
            return IpcResponse.Success(host.GetStatus());
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or InvalidDataException
                                       or IOException or TimeoutException or UnauthorizedAccessException
                                       or Hardware.PawnIoException)
        {
            return new IpcResponse(false, ex.Message, host.GetStatus());
        }
    }
}
