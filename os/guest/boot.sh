# VioDroid OS 1.0. Loaded after Violet has mounted and checked the private disk.
# All init changes stay in the initramfs/bind mount. No remount of system.efs.
[ -c "$video" ] || violet_fail "VioDroid: missing display port"
[ -f system/etc/init/hw/violet.sh ] || violet_fail "VioDroid: unsupported system base"
busybox cp /viodroid.dex system/etc/init/hw/viodroid.dex || violet_fail "VioDroid: agent copy"
chmod 0444 system/etc/init/hw/viodroid.dex
cat > system/etc/init/hw/frames.sh <<'END_SERVICE'
#!/system/bin/sh
export CLASSPATH=/system/etc/init/hw/viodroid.dex
# The host opens the video connection only while at least one window exists.
# A closed port releases all the displays owned by this app_process.
while :; do
    if read -r request < "$1" && [ "$request" = "VD10" ]; then
        /system/bin/app_process /system/bin org.viodroid.Display "$1"
    fi
    sleep 0.2
done
END_SERVICE
chmod 0755 system/etc/init/hw/frames.sh
busybox sed -i 's/group shell graphics$/group shell graphics input/' "$config"
cat >> "$config" <<'END_CONFIG'

on property:sys.boot_completed=1
    setprop sys.viodroid.version 1.0
    start viodroid_profile

service viodroid_profile /system/bin/sh /system/etc/init/hw/viodroid-profile.sh
    class late_start
    user shell
    group shell
    disabled
    oneshot
    seclabel u:r:shell:s0
END_CONFIG
cat > system/etc/init/hw/viodroid-profile.sh <<'END_PROFILE'
#!/system/bin/sh
# The default screen remains private to the VM. External windows own their content.
# Runtime capabilities are read by the manager from Android system properties.
# Do not advertise extra ABIs or install third-party translation libraries.
settings put secure show_ime_with_hard_keyboard 0
settings put global window_animation_scale 0
settings put global transition_animation_scale 0
settings put global animator_duration_scale 0
settings put global stay_on_while_plugged_in 7
settings put secure screensaver_enabled 0
settings put global force_resizable_activities 1
settings put system screen_off_timeout 2147483647
END_PROFILE
chmod 0755 system/etc/init/hw/viodroid-profile.sh
