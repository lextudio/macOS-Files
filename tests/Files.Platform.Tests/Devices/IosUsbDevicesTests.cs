// Copyright (c) Files Community
// Licensed under the MIT License.

using System.Linq;
using Files.Platform.Abstractions.Devices;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Files.Platform.Tests.Devices
{
	[TestClass]
	public sealed class IosUsbDevicesTests
	{
		// The shape of `ioreg -p IOUSB -l -w0`: a controller, a hub with a disk and an iPad below it, and an iPhone
		internal const string Tree = """
			+-o Root  <class IORegistryEntry, id 0x100000100, retain 36>
			  +-o AppleT6000USBXHCI@01000000  <class AppleT6000USBXHCI, id 0x1000003d6, registered, matched, active, busy 0 (5 ms), retain 95>
			  | |   "locationID" = 16777216
			  | +-o USB2.0 Hub@01100000  <class IOUSBHostDevice, id 0x100000a98, registered, matched, active, busy 0 (9 ms), retain 39>
			  |   | {
			  |   |   "locationID" = 17825792
			  |   |   "USB Product Name" = "USB2.0 Hub"
			  |   |   "USB Vendor Name" = "VIA Labs, Inc."
			  |   | }
			  |   |
			  |   +-o My Passport 082A@01110000  <class IOUSBHostDevice, id 0x100000c39, registered, matched, active, busy 0 (2 ms), retain 287>
			  |   |     "USB Product Name" = "My Passport 082A"
			  |   |     "locationID" = 17891328
			  |   |     "USB Vendor Name" = "Western Digital"
			  |   +-o iPad@01140000  <class IOUSBHostDevice, id 0x100000d11, registered, matched, active, busy 0 (3 ms), retain 30>
			  |       {
			  |         "USB Serial Number" = "000081030000000000000001"
			  |         "USB Vendor Name" = "Apple Inc."
			  |         "kUSBProductString" = "iPad"
			  |         "USB Product Name" = "iPad"
			  |         "SupportsIPhoneOS" = Yes
			  |         "locationID" = 18087936
			  |       }
			  +-o AppleT6000USBXHCI@00000000  <class AppleT6000USBXHCI, id 0x10000034d, registered, matched, active, busy 0 (7 ms), retain 753>
			    |   "locationID" = 0
			    +-o iPhone@00100000  <class IOUSBHostDevice, id 0x100000e22, registered, matched, active, busy 0 (1 ms), retain 30>
			        {
			          "SupportsIPhoneOS" = Yes
			          "USB Product Name" = "iPhone"
			          "locationID" = 1048576
			        }
			""";

		[TestMethod]
		public void OnlyTheIosDevicesAreReturned()
		{
			var devices = IosUsbDevices.Parse(Tree);

			CollectionAssert.AreEqual(
				new[] { new ConnectedIosDevice("18087936", "iPad", false), new ConnectedIosDevice("1048576", "iPhone", true) },
				devices.ToArray());
		}

		[TestMethod]
		public void ATreeWithoutIosDevicesGivesNone()
		{
			var tree = Tree.Replace("\"SupportsIPhoneOS\" = Yes", "\"SupportsIPhoneOS\" = No");

			Assert.AreEqual(0, IosUsbDevices.Parse(tree).Count);
			Assert.AreEqual(0, IosUsbDevices.Parse(string.Empty).Count);
		}

		[TestMethod]
		public void TheNodeNameIdentifiesADeviceWithoutALocation()
		{
			var tree = "+-o iPod touch@00130000  <class IOUSBHostDevice, id 0x1, retain 3>\n    \"SupportsIPhoneOS\" = Yes\n    \"USB Product Name\" = \"iPod\"\n";

			CollectionAssert.AreEqual(new[] { new ConnectedIosDevice("iPod touch@00130000", "iPod", true) }, IosUsbDevices.Parse(tree).ToArray());
		}

		[TestMethod]
		public void ADeviceWithoutAProductNameIsSkipped()
		{
			var tree = "+-o Unknown@00130000  <class IOUSBHostDevice, id 0x1, retain 3>\n    \"SupportsIPhoneOS\" = Yes\n";

			Assert.AreEqual(0, IosUsbDevices.Parse(tree).Count);
		}

		[TestMethod]
		public void APropertyThatOnlyStartsWithTheNameIsNotTaken()
		{
			// "locationIDs" and a product name that mentions "+-o " must not be mistaken for a property or a node
			var tree = "+-o iPad@00130000  <class IOUSBHostDevice, id 0x1, retain 3>\n"
				+ "    \"locationIDs\" = 7\n"
				+ "    \"SupportsIPhoneOS\" = Yes\n"
				+ "    \"USB Product Name\" = \"iPad +-o Pro\"\n";

			CollectionAssert.AreEqual(new[] { new ConnectedIosDevice("iPad@00130000", "iPad +-o Pro", false) }, IosUsbDevices.Parse(tree).ToArray());
		}

		[TestMethod]
		[DataRow("iPhone", true)]
		[DataRow("iPod", true)]
		[DataRow("iPad", false)]
		public void PhonesAndTabletsAreToldApart(string product, bool isPhone)
		{
			var tree = $"+-o {product}@00130000  <class IOUSBHostDevice, id 0x1, retain 3>\n    \"SupportsIPhoneOS\" = Yes\n    \"USB Product Name\" = \"{product}\"\n";

			Assert.AreEqual(isPhone, IosUsbDevices.Parse(tree).Single().IsPhone);
		}

		[TestMethod]
		public void TheOutputFilteredToIosDevicesIsParsedToo()
		{
			// The shape of `ioreg -p IOUSB -l -w0 -r -k SupportsIPhoneOS`: each device starts at the left margin
			// and its properties are wrapped in braces
			var tree = "+-o iPad@00140000  <class IOUSBHostDevice, id 0x100000c54, registered, matched, active, busy 0 (2 ms), retain 32>\n"
				+ "    {\n"
				+ "      \"USB Product Name\" = \"iPad\"\n"
				+ "      \"SupportsIPhoneOS\" = Yes\n"
				+ "      \"locationID\" = 1310720\n"
				+ "    }\n"
				+ "    \n"
				+ "+-o iPhone@00130000  <class IOUSBHostDevice, id 0x100000c60, registered, matched, active, busy 0 (2 ms), retain 30>\n"
				+ "    {\n"
				+ "      \"SupportsIPhoneOS\" = Yes\n"
				+ "      \"USB Product Name\" = \"iPhone\"\n"
				+ "      \"locationID\" = 1245184\n"
				+ "    }\n";

			var devices = IosUsbDevices.Parse(tree);

			Assert.AreEqual(2, devices.Count);
			Assert.AreEqual(new ConnectedIosDevice("1310720", "iPad", false), devices[0]);
			Assert.AreEqual(new ConnectedIosDevice("1245184", "iPhone", true), devices[1]);
		}

		[TestMethod]
		[DataRow("\"Lex's \"iPad\"\"", "Lex's \"iPad\"")]
		[DataRow("\"\"Work\" iPad\"", "\"Work\" iPad")]
		[DataRow("\"\"", "")]
		[DataRow("iPad", "iPad")]
		public void OnlyTheOuterQuotesOfANameAreRemoved(string printed, string expected)
		{
			var tree = $"+-o iPad@00130000  <class IOUSBHostDevice, id 0x1, retain 3>\n    \"SupportsIPhoneOS\" = Yes\n    \"USB Product Name\" = {printed}\n";

			var devices = IosUsbDevices.Parse(tree);

			// A device without a name is not listed
			Assert.AreEqual(expected, devices.Count == 0 ? "" : devices[0].Name);
		}
	}
}
