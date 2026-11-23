"""Compatibility entry point. v0.4 imports real 60fps video, not old static poses.
Usage: python prepare-art.py <official motion-chatgpt-60fps.zip> <ffmpeg executable>
"""
from pathlib import Path
import runpy
runpy.run_path(str(Path(__file__).with_name('prepare-motion60.py')),run_name='__main__')
