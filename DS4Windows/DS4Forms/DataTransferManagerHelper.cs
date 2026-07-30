using System;
using System.Runtime.InteropServices;
using Windows.ApplicationModel.DataTransfer;
using WinRT;

namespace DS4WinWPF.DS4Forms
{
    /// <summary>
    /// Wraps the COM interop needed to show the native Windows "Share" popup
    /// (the same one Explorer/UWP/WinUI apps use) from a plain WPF window.
    ///
    /// WPF windows aren't WinRT/CoreWindow-backed, so DataTransferManager's
    /// normal static "GetForCurrentView" doesn't work here - a Win32/WPF app
    /// has to go through IDataTransferManagerInterop instead, using the
    /// window's HWND. This is the standard pattern Microsoft documents for
    /// Win32 apps; see:
    /// https://github.com/microsoft/Windows-classic-samples/blob/main/Samples/ShareSource/wpf/DataTransferManagerHelper.cs
    ///
    /// Note: that sample predates .NET 5's CsWinRT-based projection, which
    /// removed WindowsRuntimeMarshal.GetActivationFactory. The modern
    /// equivalent is DataTransferManager.As&lt;IDataTransferManagerInterop&gt;()
    /// (the CsWinRT "As" cast), used below.
    /// </summary>
    internal static class DataTransferManagerHelper
    {
        // GUID of the DataTransferManager runtime class itself - required by
        // GetForWindow to know which interface to hand back.
        private static readonly Guid _dtm_iid =
            new Guid(0xa5caee9b, 0x8708, 0x49d1, 0x8d, 0x36, 0x67, 0xd2, 0x5a, 0x8d, 0xa0, 0x0c);

        private static IDataTransferManagerInterop DataTransferManagerInterop =>
            DataTransferManager.As<IDataTransferManagerInterop>();

        /// <summary>
        /// Gets (or creates) the DataTransferManager tied to a specific
        /// window handle. Call this once per window and keep a reference -
        /// you need the same instance both to set up DataRequested and to
        /// eventually show the share UI.
        /// </summary>
        public static DataTransferManager GetForWindow(IntPtr hwnd)
        {
            IntPtr nativePointer = DataTransferManagerInterop.GetForWindow(hwnd, _dtm_iid);
            return WinRT.MarshalInterface<DataTransferManager>.FromAbi(nativePointer);
        }

        /// <summary>
        /// Pops open the native Share UI anchored to the given window.
        /// Must be called after a DataRequested handler has been attached
        /// to the DataTransferManager returned by GetForWindow, or the
        /// share sheet will open with nothing to share.
        /// </summary>
        public static void ShowShareUIForWindow(IntPtr hwnd)
        {
            DataTransferManagerInterop.ShowShareUIForWindow(hwnd);
        }

        // This COM interface isn't exposed by the WinRT projection by
        // default (it's a Win32-only interop shim), so it has to be
        // declared by hand - same GUID/signature Microsoft's own sample
        // and docs use. GetForWindow returns a raw IntPtr (not
        // DataTransferManager directly) because CsWinRT's projection
        // doesn't auto-marshal a bare COM interop return value into the
        // managed WinRT type - that has to be done explicitly via
        // WinRT.MarshalInterface, see GetForWindow() above.
        [ComImport, Guid("3A3DCD6C-3EAB-43DC-BCDE-45671CE800C8")]
        [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IDataTransferManagerInterop
        {
            IntPtr GetForWindow(
                [In] IntPtr appWindow,
                [In] ref Guid riid);

            void ShowShareUIForWindow(IntPtr appWindow);
        }
    }
}
