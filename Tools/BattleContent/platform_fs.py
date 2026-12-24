#!/usr/bin/env python3
"""跨平台文件锁、原子文件交换与安全目录发布，统一支持 Windows、macOS 与 Linux。"""

from contextlib import contextmanager
import ctypes
import errno
import os
from pathlib import Path
import shutil
import sys
import time
import uuid

if sys.platform == "win32":
    import msvcrt
else:
    import fcntl


@contextmanager
def exclusive_lock(lock_path):
    """获取非阻塞独占文件锁；被占用时统一抛出 BlockingIOError。"""
    path = Path(lock_path)
    path.parent.mkdir(parents=True, exist_ok=True)
    with path.open("a+b") as handle:
        if sys.platform == "win32":
            handle.seek(0, os.SEEK_END)
            if handle.tell() == 0:
                handle.write(b"\0")
                handle.flush()
            handle.seek(0)
            try:
                msvcrt.locking(handle.fileno(), msvcrt.LK_NBLCK, 1)
            except OSError as error:
                if error.errno in (errno.EACCES, errno.EDEADLK, errno.EDEADLOCK):
                    raise BlockingIOError("lock busy") from error
                raise
            try:
                yield
            finally:
                handle.seek(0)
                try:
                    msvcrt.locking(handle.fileno(), msvcrt.LK_UNLCK, 1)
                except OSError:
                    pass
        else:
            fcntl.flock(handle.fileno(), fcntl.LOCK_EX | fcntl.LOCK_NB)
            try:
                yield
            finally:
                try:
                    fcntl.flock(handle.fileno(), fcntl.LOCK_UN)
                except OSError:
                    pass


def _win32_replace_file(candidate, source):
    """使用 Win32 ReplaceFileW 原子替换目标并将原目标字节保留回 candidate 路径。"""
    kernel32 = ctypes.WinDLL("kernel32", use_last_error=True)
    replace_fn = getattr(kernel32, "ReplaceFileW", None)
    if replace_fn is None:
        raise OSError(errno.ENOTSUP, "此 Windows 环境缺少 ReplaceFileW，拒绝覆盖")
    replace_fn.argtypes = [
        ctypes.c_wchar_p,
        ctypes.c_wchar_p,
        ctypes.c_wchar_p,
        ctypes.c_uint32,
        ctypes.c_void_p,
        ctypes.c_void_p,
    ]
    replace_fn.restype = ctypes.c_int

    candidate_path = Path(candidate)
    source_path = Path(source)
    backup_path = candidate_path.with_name(f"{candidate_path.name}.displaced-{uuid.uuid4().hex[:8]}")
    ok = replace_fn(str(source_path), str(candidate_path), str(backup_path), 0, None, None)
    if not ok:
        win_error = ctypes.get_last_error()
        # ERROR_NOT_SAME_DEVICE (17) -> EXDEV; ERROR_NOT_SUPPORTED (50) -> ENOTSUP; ERROR_ACCESS_DENIED/SHARING_VIOLATION -> EACCES
        mapped = {17: errno.EXDEV, 50: errno.ENOTSUP, 5: errno.EACCES, 32: errno.EACCES}.get(win_error, errno.EIO)
        raise OSError(mapped, f"Win32 ReplaceFileW 失败 (error={win_error})，旧文件保留")
    # 将 ReplaceFileW 保存的原始文件移回 candidate 路径，与 POSIX RENAME_SWAP 语义保持一致。
    os.replace(backup_path, candidate_path)


def atomic_exchange_file(candidate, source):
    """
    原子交换 candidate 与 source 两个已存在的文件：
    成功后 source 获得新内容，candidate 保留被替换下来的原始字节。
    平台或文件系统不支持时抛出 OSError，绝不回落到破坏性覆盖写入。
    """
    if sys.platform == "win32":
        _win32_replace_file(candidate, source)
        return

    library = ctypes.CDLL(None, use_errno=True)
    if sys.platform == "darwin":
        function = getattr(library, "renameatx_np", None)
        directory_fd = -2
    elif sys.platform.startswith("linux"):
        function = getattr(library, "renameat2", None)
        directory_fd = -100
    else:
        function = None

    if function is None:
        raise OSError(errno.ENOTSUP, "此平台没有可用的原子文件交换，拒绝覆盖")

    function.argtypes = [ctypes.c_int, ctypes.c_char_p, ctypes.c_int, ctypes.c_char_p, ctypes.c_uint]
    function.restype = ctypes.c_int
    result = function(directory_fd, os.fsencode(candidate), directory_fd, os.fsencode(source), 2)
    if result:
        raise OSError(ctypes.get_errno(), "原子文件交换失败，拒绝回落到覆盖写入")


def _win32_rename_with_retry(source, target, max_attempts=12, base_delay_seconds=0.05):
    """Windows 下对目录 rename 做有限退避重试，规避杀毒扫描或 Unity 文件监视导致的瞬时 WinError 5/32。"""
    for attempt in range(max_attempts):
        try:
            os.rename(source, target)
            return
        except PermissionError as error:
            win_err = getattr(error, "winerror", None)
            if win_err not in (5, 32) or attempt + 1 >= max_attempts:
                raise
            time.sleep(base_delay_seconds * (attempt + 1))


def publish_directory(generated, destination):
    """
    将临时生成的目录发布到 destination：
    - macOS / Linux 使用内核双路径原子目录交换；
    - Windows 在同卷使用临时备份路径切换，失败时立即回滚，且不在 destination 同级残留目录。
    """
    generated_path = Path(generated)
    destination_path = Path(destination)
    if not destination_path.exists():
        if sys.platform == "win32":
            _win32_rename_with_retry(generated_path, destination_path)
        else:
            os.rename(generated_path, destination_path)
        return

    if sys.platform == "win32":
        backup_path = generated_path.parent / f".previous-output-{uuid.uuid4().hex[:8]}"
        _win32_rename_with_retry(destination_path, backup_path)
        try:
            _win32_rename_with_retry(generated_path, destination_path)
        except OSError as error:
            try:
                if not destination_path.exists() and backup_path.exists():
                    _win32_rename_with_retry(backup_path, destination_path)
            except OSError:
                pass
            raise OSError(error.errno or errno.EIO, f"目录发布失败并已尝试回滚：{error}") from error
        # 成功后将旧目录移动到原 generated 路径，供外层 stage 统一清理。
        try:
            _win32_rename_with_retry(backup_path, generated_path, max_attempts=4)
        except OSError:
            shutil.rmtree(backup_path, ignore_errors=True)
        return

    library = ctypes.CDLL(None, use_errno=True)
    if sys.platform == "darwin":
        function = getattr(library, "renameatx_np", None)
        directory_fd = -2
    elif sys.platform.startswith("linux"):
        function = getattr(library, "renameat2", None)
        directory_fd = -100
    else:
        function = None

    if function is None:
        raise OSError(errno.ENOTSUP, "此平台没有已验证的原子目录交换，拒绝覆盖旧输出")

    function.argtypes = [ctypes.c_int, ctypes.c_char_p, ctypes.c_int, ctypes.c_char_p, ctypes.c_uint]
    function.restype = ctypes.c_int
    result = function(directory_fd, os.fsencode(generated_path), directory_fd, os.fsencode(destination_path), 2)
    if result:
        raise OSError(ctypes.get_errno(), "原子目录交换失败，旧输出保留")


def staging_parent_for(preferred_root, destination):
    """选择与目标路径同一驱动器/卷的暂存父目录，避免跨盘 rename 失败。"""
    preferred = Path(preferred_root).resolve()
    target = Path(destination).resolve()
    if sys.platform == "win32" and preferred.drive.lower() != target.drive.lower():
        return target.parent
    return preferred
