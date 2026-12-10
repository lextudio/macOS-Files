// Copyright (c) Files Community
// Licensed under the MIT License.

using System;
using System.Runtime.InteropServices;

namespace Files.Platform.MacOS
{
	/// <summary>
	/// Tells the window chrome when the app is activated or deactivated. AppKit reports this with notifications
	/// that are delivered to an Objective-C object, so a small observer class is registered with the runtime.
	/// </summary>
	internal static unsafe partial class MacOSAppActivation
	{
		private const string ObjC = "/usr/lib/libobjc.A.dylib";
		private const string ObserverClassName = "FilesAppActivationObserver";
		private const string DidBecomeActive = "NSApplicationDidBecomeActiveNotification";
		private const string DidResignActive = "NSApplicationDidResignActiveNotification";

		private static readonly object Gate = new();
		private static WeakReference<MacOSWindowChrome>? watched;
		private static bool registered;

		/// <summary>Makes <paramref name="chrome"/> the window that is told when the app is activated or deactivated.</summary>
		public static void Watch(MacOSWindowChrome chrome)
		{
			lock (Gate)
			{
				watched = new WeakReference<MacOSWindowChrome>(chrome);
				if (registered)
					return;

				// The observer lives as long as the process, like the app it observes
				registered = true;
				var observerClass = objc_allocateClassPair(MacOSObjC.Class("NSObject"), ObserverClassName, 0);
				if (observerClass == IntPtr.Zero)
					return;

				// "v@:@": returns void, takes self, the selector and the notification
				var selector = MacOSObjC.Sel("applicationActiveChanged:");
				class_addMethod(observerClass, selector, (IntPtr)(delegate* unmanaged<IntPtr, nint, IntPtr, void>)&OnActiveChanged, "v@:@");
				objc_registerClassPair(observerClass);

				var pool = MacOSObjC.AutoreleasePoolPush();
				try
				{
					var observer = MacOSObjC.Msg(MacOSObjC.Msg(observerClass, MacOSObjC.Sel("alloc")), MacOSObjC.Sel("init"));
					var center = MacOSObjC.Msg(MacOSObjC.Class("NSNotificationCenter"), MacOSObjC.Sel("defaultCenter"));
					foreach (var name in new[] { DidBecomeActive, DidResignActive })
						MacOSObjC.MsgVoid(center, MacOSObjC.Sel("addObserver:selector:name:object:"), observer, selector, MacOSObjC.NSString(name), IntPtr.Zero);
				}
				finally
				{
					MacOSObjC.AutoreleasePoolPop(pool);
				}
			}
		}

		/// <summary>Stops telling <paramref name="chrome"/>; the observer itself stays registered.</summary>
		public static void Unwatch(MacOSWindowChrome chrome)
		{
			lock (Gate)
			{
				if (watched is not null && watched.TryGetTarget(out var current) && ReferenceEquals(current, chrome))
					watched = null;
			}
		}

		[UnmanagedCallersOnly]
		private static void OnActiveChanged(IntPtr self, nint selector, IntPtr notification)
		{
			try
			{
				MacOSWindowChrome? chrome = null;
				lock (Gate)
					watched?.TryGetTarget(out chrome);

				chrome?.SyncBackdropStateWithApp();
			}
			catch (Exception)
			{
				// An exception must not cross into AppKit
			}
		}

		[LibraryImport(ObjC, EntryPoint = "objc_allocateClassPair", StringMarshalling = StringMarshalling.Utf8)]
		private static partial IntPtr objc_allocateClassPair(IntPtr superclass, string name, nint extraBytes);

		[LibraryImport(ObjC, EntryPoint = "class_addMethod", StringMarshalling = StringMarshalling.Utf8)]
		[return: MarshalAs(UnmanagedType.U1)]
		private static partial bool class_addMethod(IntPtr cls, nint name, IntPtr implementation, string types);

		[LibraryImport(ObjC, EntryPoint = "objc_registerClassPair")]
		private static partial void objc_registerClassPair(IntPtr cls);
	}
}
