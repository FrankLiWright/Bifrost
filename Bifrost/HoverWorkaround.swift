import UIKit

// MARK: - The "hard workaround" for the missing hover API
//
// Xcode 14.2 ships the iOS 16.2 SDK, which predates most of the Apple Pencil
// hover surface on UIHoverGestureRecognizer:
//   - altitudeAngle / azimuthAngle(in:) / azimuthUnitVector(in:) — iOS 16.4
//   - rollAngle (Apple Pencil Pro barrel roll)                    — iOS 17.5
// Only `zOffset` (iOS 16.1) is present in this SDK.
//
// All of these members DO exist at runtime on iPadOS 26. Instead of the SDK
// we declare the Objective-C selectors ourselves and dispatch through this
// protocol. A successful `as?` cast proves the running system implements
// every requirement; on older systems the cast returns nil and the app
// degrades gracefully to location + zOffset only.
@objc protocol ApplePencilHoverMetrics {
    var altitudeAngle: CGFloat { get }
    var rollAngle: CGFloat { get }
    func azimuthAngle(in view: UIView?) -> CGFloat
    func azimuthUnitVector(in view: UIView?) -> CGVector
}

extension UIHoverGestureRecognizer {
    /// Pencil hover metrics, or nil when the running OS doesn't provide them.
    var pencilMetrics: ApplePencilHoverMetrics? {
        return self as? ApplePencilHoverMetrics
    }
}
