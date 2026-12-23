// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
package aftory.conformance;

/** A dependency of the conformance application, in a JAR of its own. */
public final class Library {
    private Library() {
    }

    public static String ready() {
        return "{\"ready\":true}";
    }
}
